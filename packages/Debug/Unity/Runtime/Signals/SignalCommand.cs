using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum SignalCommandStatus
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

        public SignalCommand(string nodeId, string action, IReadOnlyDictionary<string, SignalValue>? arguments = null)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(nodeId));
            }

            if (string.IsNullOrWhiteSpace(action))
            {
                throw new ArgumentException("Action must not be empty or whitespace.", nameof(action));
            }

            NodeId = nodeId;
            Action = action;
            if (arguments is null || arguments.Count == 0)
            {
                Arguments = _emptyArguments;
            }
            else
            {
                var copy = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
                foreach (var pair in arguments)
                {
                    if (!string.IsNullOrWhiteSpace(pair.Key))
                    {
                        copy[pair.Key] = pair.Value;
                    }
                }

                Arguments = new ReadOnlyDictionary<string, SignalValue>(copy);
            }
        }

        public string NodeId { get; }

        public string Action { get; }

        public IReadOnlyDictionary<string, SignalValue> Arguments { get; }

        public bool TryGetArgument(string name, out SignalValue value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                value = SignalValue.None;
                return false;
            }

            return Arguments.TryGetValue(name, out value);
        }

        public static SignalCommand Invoke(string nodeId) => new(nodeId, SignalActions.Invoke);

        public static SignalCommand Close(string nodeId) => new(nodeId, SignalActions.Close);

        public static SignalCommand SetValue(string nodeId, SignalValue value) =>
            new(
                nodeId,
                SignalActions.SetValue,
                new Dictionary<string, SignalValue>(1, StringComparer.Ordinal) { [SignalActions.ValueArgument] = value }
            );
    }

    public readonly struct SignalResult
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyPayload = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

        private readonly IReadOnlyDictionary<string, SignalValue>? _payload;

        private SignalResult(
            SignalCommandStatus status,
            string? errorCode,
            string? message,
            IReadOnlyDictionary<string, SignalValue>? payload
        )
        {
            Status = status;
            ErrorCode = errorCode;
            Message = message;
            _payload = payload;
        }

        public SignalCommandStatus Status { get; }

        public bool IsSuccess => Status == SignalCommandStatus.Succeeded;

        public string? ErrorCode { get; }

        public string? Message { get; }

        public IReadOnlyDictionary<string, SignalValue> Payload => _payload ?? _emptyPayload;

        public static SignalResult Succeeded(
            string? message = null,
            IReadOnlyDictionary<string, SignalValue>? payload = null
        ) => new(SignalCommandStatus.Succeeded, null, message, CopyPayload(payload));

        public static SignalResult Rejected(string errorCode, string? message = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("Error code must not be empty or whitespace.", nameof(errorCode));
            }

            return new(SignalCommandStatus.Rejected, errorCode, message, null);
        }

        public static SignalResult Failed(string errorCode, string? message = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("Error code must not be empty or whitespace.", nameof(errorCode));
            }

            return new(SignalCommandStatus.Failed, errorCode, message, null);
        }

        public static SignalResult Cancelled(string? message = null) =>
            new(SignalCommandStatus.Cancelled, "Cancelled", message ?? "Command was cancelled.", null);

        private static ReadOnlyDictionary<string, SignalValue>? CopyPayload(
            IReadOnlyDictionary<string, SignalValue>? payload
        )
        {
            if (payload is null || payload.Count == 0)
            {
                return null;
            }

            var copy = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
            foreach (var pair in payload)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key))
                {
                    copy[pair.Key] = pair.Value;
                }
            }

            return new ReadOnlyDictionary<string, SignalValue>(copy);
        }
    }

    public sealed class SignalCommandResult
    {
        public SignalCommandResult(
            string commandId,
            SignalCommand command,
            SignalResult result,
            long revision,
            DateTimeOffset completedAtUtc
        )
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty or whitespace.", nameof(commandId));
            }

            CommandId = commandId;
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Result = result;
            Revision = revision;
            CompletedAtUtc = completedAtUtc;
        }

        public string CommandId { get; }

        public SignalCommand Command { get; }

        public SignalResult Result { get; }

        public long Revision { get; }

        public DateTimeOffset CompletedAtUtc { get; }

        public SignalCommandStatus Status => Result.Status;

        public bool IsSuccess => Result.IsSuccess;
    }

    public sealed class SignalCommandHandle
    {
        public SignalCommandHandle(string commandId, Task<SignalCommandResult> completion)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty or whitespace.", nameof(commandId));
            }

            CommandId = commandId;
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
        }

        public string CommandId { get; }

        public Task<SignalCommandResult> Completion { get; }
    }

    public sealed class SignalCommandRequest
    {
        private readonly SignalHost _host;
        private readonly string _nodeId;
        private readonly string _action;
        private Dictionary<string, SignalValue>? _arguments;

        internal SignalCommandRequest(SignalHost host, string nodeId, string action)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(nodeId));
            }

            if (string.IsNullOrWhiteSpace(action))
            {
                throw new ArgumentException("Action must not be empty or whitespace.", nameof(action));
            }

            _host = host;
            _nodeId = nodeId;
            _action = action;
        }

        public SignalCommandRequest WithArgument(string name, SignalValue value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Argument name must not be empty or whitespace.", nameof(name));
            }

            _arguments ??= new Dictionary<string, SignalValue>(StringComparer.Ordinal);
            _arguments[name] = value;
            return this;
        }

        public SignalCommandRequest WithArgument(string name, bool value) =>
            WithArgument(name, SignalValue.FromBool(value));

        public SignalCommandRequest WithArgument(string name, double value) =>
            WithArgument(name, SignalValue.FromNumber(value));

        public SignalCommandRequest WithArgument(string name, string? value) =>
            WithArgument(name, SignalValue.FromString(value));

        public SignalCommand Build() => new(_nodeId, _action, _arguments);

        public SignalCommandHandle Enqueue(CancellationToken cancellationToken = default) =>
            _host.Enqueue(Build(), cancellationToken);

        public Task<SignalCommandResult> SendAsync(CancellationToken cancellationToken = default) =>
            _host.SendAsync(Build(), cancellationToken);
    }
}
