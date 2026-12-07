using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    public enum SignalStatus
    {
        Pending = 0,
        Succeeded = 1,
        Rejected = 2,
        Failed = 3,
        Cancelled = 4,
    }

    public sealed class SignalCommand
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyArguments = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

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

        public string NodeId { get; }

        public string Action { get; }

        public IReadOnlyDictionary<string, SignalValue> Arguments { get; }

        public string? CorrelationId { get; }

        public bool TryGetArgument(string name, out SignalValue value) => Arguments.TryGetValue(name, out value);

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

        public SignalCommand WithArg(string name, bool value) => WithArg(name, SignalValue.From(value));

        public SignalCommand WithArg(string name, int value) => WithArg(name, SignalValue.From(value));

        public SignalCommand WithArg(string name, long value) => WithArg(name, SignalValue.From(value));

        public SignalCommand WithArg(string name, double value) => WithArg(name, SignalValue.From(value));

        public SignalCommand WithArg(string name, string? value) => WithArg(name, SignalValue.From(value));

        public SignalCommand WithCorrelationId(string? correlationId) =>
            new SignalCommand(NodeId, Action, Arguments, correlationId);

        public static SignalCommand For(string nodeId, string action) => new SignalCommand(nodeId, action);

        public static SignalCommand Invoke(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Invoke, null, correlationId);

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

        public static SignalCommand Close(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Close, null, correlationId);
    }

    public readonly struct SignalCommandRequest
    {
        private readonly SignalHost _host;
        private readonly SignalCommand _command;

        internal SignalCommandRequest(SignalHost host, SignalCommand command)
        {
            _host = host;
            _command = command;
        }

        public SignalCommand Command => _command;

        public SignalCommandRequest WithArg(string name, SignalValue value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithArg(string name, bool value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithArg(string name, int value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithArg(string name, long value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithArg(string name, double value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithArg(string name, string? value) =>
            new SignalCommandRequest(_host, _command.WithArg(name, value));

        public SignalCommandRequest WithCorrelationId(string? correlationId) =>
            new SignalCommandRequest(_host, _command.WithCorrelationId(correlationId));

        public SignalCommandHandle Enqueue(CancellationToken cancellationToken = default) =>
            _host.Enqueue(_command, cancellationToken);

        public Task<SignalCommandResult> ExecuteAsync(CancellationToken cancellationToken = default) =>
            _host.SendAsync(_command, cancellationToken);
    }

    public readonly struct SignalResult : IEquatable<SignalResult>
    {
        private SignalResult(SignalStatus status, string? errorCode, string? errorMessage)
        {
            Status = status;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        public SignalStatus Status { get; }

        public string? ErrorCode { get; }

        public string? ErrorMessage { get; }

        public bool IsSuccess => Status == SignalStatus.Succeeded;

        public static SignalResult Succeeded() => new SignalResult(SignalStatus.Succeeded, null, null);

        public static SignalResult Rejected(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Rejected, errorCode, errorMessage);
        }

        public static SignalResult Failed(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Failed, errorCode, errorMessage);
        }

        public static SignalResult Cancelled(string? errorMessage = null) =>
            new SignalResult(SignalStatus.Cancelled, "Cancelled", errorMessage);

        public bool Equals(SignalResult other) =>
            Status == other.Status
            && string.Equals(ErrorCode, other.ErrorCode, StringComparison.Ordinal)
            && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is SignalResult other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Status, ErrorCode, ErrorMessage);

        public static bool operator ==(SignalResult left, SignalResult right) => left.Equals(right);

        public static bool operator !=(SignalResult left, SignalResult right) => !left.Equals(right);

        public override string ToString() => ErrorCode is null ? Status.ToString() : Status + " (" + ErrorCode + ")";
    }

    public sealed class SignalCommandResult
    {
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

        public string CommandId { get; }

        public SignalCommand Command { get; }

        public SignalStatus Status { get; }

        public bool IsSuccess => Status == SignalStatus.Succeeded;

        public string? ErrorCode { get; }

        public string? ErrorMessage { get; }

        public DateTimeOffset CompletedAtUtc { get; }
    }

    public sealed class SignalCommandHandle
    {
        public SignalCommandHandle(string commandId, Task<SignalCommandResult> completion)
        {
            CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
        }

        public string CommandId { get; }

        public Task<SignalCommandResult> Completion { get; }
    }
}
