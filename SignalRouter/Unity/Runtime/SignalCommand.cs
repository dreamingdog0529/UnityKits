using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Represents the execution lifecycle status of a <see cref="SignalCommand"/>.
    /// </summary>
    public enum SignalStatus
    {
        /// <summary>The command is queued and awaiting execution.</summary>
        Pending = 0,

        /// <summary>The command executed and succeeded.</summary>
        Succeeded = 1,

        /// <summary>The command was rejected due to validation or state constraints.</summary>
        Rejected = 2,

        /// <summary>The command failed due to an unexpected error or invalid node result.</summary>
        Failed = 3,

        /// <summary>The command was cancelled before or during execution.</summary>
        Cancelled = 4,
    }

    /// <summary>
    /// Immutable command targeting a registered signal node.
    /// </summary>
    public sealed class SignalCommand
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyArguments = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

        /// <summary>Initializes a new <see cref="SignalCommand"/>.</summary>
        public SignalCommand(
            string nodeId,
            string action,
            IReadOnlyDictionary<string, SignalValue>? arguments = null,
            string? correlationId = null
        )
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId must not be empty.", nameof(nodeId));
            }

            if (string.IsNullOrWhiteSpace(action))
            {
                throw new ArgumentException("Action must not be empty.", nameof(action));
            }

            NodeId = nodeId;
            Action = action;
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId;

            if (arguments is null || arguments.Count == 0)
            {
                Arguments = _emptyArguments;
            }
            else
            {
                var copy = new Dictionary<string, SignalValue>(arguments.Count, StringComparer.Ordinal);
                foreach (var pair in arguments)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                    {
                        throw new ArgumentException("Argument names must not be empty.", nameof(arguments));
                    }

                    copy[pair.Key] = pair.Value;
                }

                Arguments = new ReadOnlyDictionary<string, SignalValue>(copy);
            }
        }

        /// <summary>Gets the target node identifier.</summary>
        public string NodeId { get; }

        /// <summary>Gets the action name to execute.</summary>
        public string Action { get; }

        /// <summary>Gets the read-only dictionary of command arguments.</summary>
        public IReadOnlyDictionary<string, SignalValue> Arguments { get; }

        /// <summary>Gets the optional correlation identifier.</summary>
        public string? CorrelationId { get; }

        /// <summary>Attempts to retrieve a named argument from <see cref="Arguments"/>.</summary>
        public bool TryGetArgument(string name, out SignalValue value) => Arguments.TryGetValue(name, out value);

        /// <summary>Returns a copy of this command with the specified argument added or updated.</summary>
        public SignalCommand WithArg(string name, SignalValue value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Argument name must not be empty.", nameof(name));
            }

            var next = new Dictionary<string, SignalValue>(Arguments.Count + 1, StringComparer.Ordinal);
            foreach (var pair in Arguments)
            {
                next[pair.Key] = pair.Value;
            }

            next[name] = value;
            return new SignalCommand(NodeId, Action, next, CorrelationId);
        }

        /// <summary>Returns a copy of this command with a boolean argument.</summary>
        public SignalCommand WithArg(string name, bool value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a copy of this command with a 32-bit integer argument.</summary>
        public SignalCommand WithArg(string name, int value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a copy of this command with a 64-bit integer argument.</summary>
        public SignalCommand WithArg(string name, long value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a copy of this command with a double-precision floating-point argument.</summary>
        public SignalCommand WithArg(string name, double value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a copy of this command with a string argument.</summary>
        public SignalCommand WithArg(string name, string? value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a copy of this command with the specified correlation identifier.</summary>
        public SignalCommand WithCorrelationId(string? correlationId) =>
            new SignalCommand(NodeId, Action, Arguments, correlationId);

        /// <summary>Creates a <see cref="SignalCommand"/> for the specified node and action.</summary>
        public static SignalCommand For(string nodeId, string action) => new SignalCommand(nodeId, action);

        /// <summary>Creates a standard <see cref="SignalActions.Invoke"/> command.</summary>
        public static SignalCommand Invoke(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Invoke, null, correlationId);

        /// <summary>Creates a standard <see cref="SignalActions.SetValue"/> command.</summary>
        public static SignalCommand SetValue(string nodeId, SignalValue value, string? correlationId = null) =>
            new SignalCommand(
                nodeId,
                SignalActions.SetValue,
                new Dictionary<string, SignalValue>(1, StringComparer.Ordinal)
                {
                    [SignalActions.ValueArgument] = value,
                },
                correlationId
            );

        /// <summary>Creates a standard <see cref="SignalActions.Close"/> command.</summary>
        public static SignalCommand Close(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Close, null, correlationId);
    }

    /// <summary>
    /// Fluent builder for configuring and dispatching a <see cref="SignalCommand"/> on a <see cref="SignalHost"/>.
    /// </summary>
    public readonly struct SignalCommandRequest
    {
        private readonly SignalHost _host;
        private readonly SignalCommand _command;

        internal SignalCommandRequest(SignalHost host, SignalCommand command)
        {
            _host = host;
            _command = command;
        }

        /// <summary>Gets the underlying <see cref="SignalCommand"/>.</summary>
        public SignalCommand Command
        {
            get
            {
                EnsureValid();
                return _command;
            }
        }

        /// <summary>Returns a request with the specified argument added or updated.</summary>
        public SignalCommandRequest WithArg(string name, SignalValue value)
        {
            EnsureValid();
            return new SignalCommandRequest(_host, _command.WithArg(name, value));
        }

        /// <summary>Returns a request with a boolean argument.</summary>
        public SignalCommandRequest WithArg(string name, bool value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a request with a 32-bit integer argument.</summary>
        public SignalCommandRequest WithArg(string name, int value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a request with a 64-bit integer argument.</summary>
        public SignalCommandRequest WithArg(string name, long value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a request with a double-precision floating-point argument.</summary>
        public SignalCommandRequest WithArg(string name, double value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a request with a string argument.</summary>
        public SignalCommandRequest WithArg(string name, string? value) => WithArg(name, SignalValue.From(value));

        /// <summary>Returns a request with the specified correlation identifier.</summary>
        public SignalCommandRequest WithCorrelationId(string? correlationId)
        {
            EnsureValid();
            return new SignalCommandRequest(_host, _command.WithCorrelationId(correlationId));
        }

        /// <summary>Enqueues the command on the target <see cref="SignalHost"/>.</summary>
        public SignalCommandHandle Enqueue(CancellationToken cancellationToken = default)
        {
            EnsureValid();
            return _host.Enqueue(_command, cancellationToken);
        }

        /// <summary>Enqueues the command and returns a task that completes with the command result.</summary>
        public Task<SignalCommandResult> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            EnsureValid();
            return _host.SendAsync(_command, cancellationToken);
        }

        private void EnsureValid()
        {
            if (_host is null || _command is null)
            {
                throw new InvalidOperationException("SignalCommandRequest is not initialized.");
            }
        }
    }

    /// <summary>
    /// Represents the outcome returned by a node after executing a <see cref="SignalCommand"/>.
    /// </summary>
    public readonly struct SignalResult : IEquatable<SignalResult>
    {
        private SignalResult(SignalStatus status, string? errorCode, string? errorMessage)
        {
            Status = status;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        /// <summary>Gets the execution status.</summary>
        public SignalStatus Status { get; }

        /// <summary>Gets the optional machine-readable error code.</summary>
        public string? ErrorCode { get; }

        /// <summary>Gets the optional human-readable error message.</summary>
        public string? ErrorMessage { get; }

        /// <summary>Gets a value indicating whether <see cref="Status"/> is <see cref="SignalStatus.Succeeded"/>.</summary>
        public bool IsSuccess => Status == SignalStatus.Succeeded;

        /// <summary>Creates a succeeded result.</summary>
        public static SignalResult Succeeded() => new SignalResult(SignalStatus.Succeeded, null, null);

        /// <summary>Creates a rejected result with the specified error code and optional message.</summary>
        public static SignalResult Rejected(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Rejected, errorCode, errorMessage);
        }

        /// <summary>Creates a failed result with the specified error code and optional message.</summary>
        public static SignalResult Failed(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Failed, errorCode, errorMessage);
        }

        /// <summary>Creates a cancelled result with an optional message.</summary>
        public static SignalResult Cancelled(string? errorMessage = null) =>
            new SignalResult(SignalStatus.Cancelled, "Cancelled", errorMessage);

        /// <inheritdoc />
        public bool Equals(SignalResult other) =>
            Status == other.Status
            && string.Equals(ErrorCode, other.ErrorCode, StringComparison.Ordinal)
            && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is SignalResult other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Status, ErrorCode, ErrorMessage);

        /// <summary>Determines whether two <see cref="SignalResult"/> values are equal.</summary>
        public static bool operator ==(SignalResult left, SignalResult right) => left.Equals(right);

        /// <summary>Determines whether two <see cref="SignalResult"/> values are not equal.</summary>
        public static bool operator !=(SignalResult left, SignalResult right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() => ErrorCode is null ? Status.ToString() : Status + " (" + ErrorCode + ")";
    }

    /// <summary>
    /// Represents the completed result of a routed <see cref="SignalCommand"/>.
    /// </summary>
    public sealed class SignalCommandResult
    {
        /// <summary>Initializes a new <see cref="SignalCommandResult"/>.</summary>
        public SignalCommandResult(
            string commandId,
            SignalCommand command,
            SignalStatus status,
            string? errorCode,
            string? errorMessage,
            DateTimeOffset completedAtUtc
        )
        {
            CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Status = status;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
            CompletedAtUtc = completedAtUtc;
        }

        /// <summary>Gets the host-assigned command identifier.</summary>
        public string CommandId { get; }

        /// <summary>Gets the executed command.</summary>
        public SignalCommand Command { get; }

        /// <summary>Gets the command execution status.</summary>
        public SignalStatus Status { get; }

        /// <summary>Gets a value indicating whether <see cref="Status"/> is <see cref="SignalStatus.Succeeded"/>.</summary>
        public bool IsSuccess => Status == SignalStatus.Succeeded;

        /// <summary>Gets the optional error code.</summary>
        public string? ErrorCode { get; }

        /// <summary>Gets the optional error message.</summary>
        public string? ErrorMessage { get; }

        /// <summary>Gets the UTC timestamp when command execution completed.</summary>
        public DateTimeOffset CompletedAtUtc { get; }
    }

    /// <summary>
    /// Handle to an enqueued <see cref="SignalCommand"/> and its completion task.
    /// </summary>
    public sealed class SignalCommandHandle
    {
        /// <summary>Initializes a new <see cref="SignalCommandHandle"/>.</summary>
        public SignalCommandHandle(string commandId, Task<SignalCommandResult> completion)
        {
            CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
        }

        /// <summary>Gets the host-assigned command identifier.</summary>
        public string CommandId { get; }

        /// <summary>Gets the task that completes when the command finishes executing.</summary>
        public Task<SignalCommandResult> Completion { get; }
    }
}
