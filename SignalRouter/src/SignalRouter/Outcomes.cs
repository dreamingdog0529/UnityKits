using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    public enum OutcomeKind
    {
        Succeeded,
        Failed,
        Rejected,
        Refused,
        NotCovered,
    }

    internal static class ReasonGuard
    {
        internal static string Required(string reason, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("A reason is required.", parameterName);
            return reason;
        }
    }

    public sealed class SideEffectResult
    {
        private SideEffectResult(OutcomeKind kind, string? reason, string? errorCode, IReadOnlyDictionary<string, StateValue>? outputs)
        {
            Kind = kind;
            Reason = reason;
            ErrorCode = errorCode;
            Outputs = outputs ?? Guard.CopyValues(null);
        }

        public OutcomeKind Kind { get; }

        public string? Reason { get; }

        public string? ErrorCode { get; }

        public IReadOnlyDictionary<string, StateValue> Outputs { get; }

        public static SideEffectResult Succeeded(IReadOnlyDictionary<string, StateValue>? outputs = null) => new SideEffectResult(OutcomeKind.Succeeded, null, null, Guard.CopyValues(outputs));

        public static SideEffectResult Failed(string reason, string? errorCode = null) => new SideEffectResult(OutcomeKind.Failed, ReasonGuard.Required(reason, nameof(reason)), errorCode, null);

        public static SideEffectResult Rejected(string reason) => new SideEffectResult(OutcomeKind.Rejected, ReasonGuard.Required(reason, nameof(reason)), null, null);

        public static SideEffectResult Refused(string reason) => new SideEffectResult(OutcomeKind.Refused, ReasonGuard.Required(reason, nameof(reason)), null, null);

        public static SideEffectResult NotCovered(string reason) => new SideEffectResult(OutcomeKind.NotCovered, ReasonGuard.Required(reason, nameof(reason)), null, null);
    }

    public sealed class SideEffectRequest
    {
        internal SideEffectRequest(OperationId operationId, string nodeId, string capability, IReadOnlyDictionary<string, StateValue> arguments, long dispatchedTick)
        {
            OperationId = operationId;
            NodeId = nodeId;
            Capability = capability;
            Arguments = arguments;
            DispatchedTick = dispatchedTick;
        }

        public OperationId OperationId { get; }

        public string NodeId { get; }

        public string Capability { get; }

        public IReadOnlyDictionary<string, StateValue> Arguments { get; }

        public long DispatchedTick { get; }
    }

    public interface ISideEffectExecutor
    {
        ValueTask<SideEffectResult> ExecuteAsync(SideEffectRequest request, CancellationToken cancellationToken);
    }

    public static class SideEffectExecutor
    {
        public static ISideEffectExecutor Create(Func<SideEffectRequest, SideEffectResult> handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new DelegateExecutor(
                (request, _) =>
                {
                    var result = handler(request);
                    if (result == null)
                        throw new InvalidOperationException("The side effect handler returned null.");
                    return new ValueTask<SideEffectResult>(result);
                }
            );
        }

        public static ISideEffectExecutor Create(Func<SideEffectRequest, CancellationToken, ValueTask<SideEffectResult>> handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new DelegateExecutor(handler);
        }

        private sealed class DelegateExecutor : ISideEffectExecutor
        {
            private readonly Func<SideEffectRequest, CancellationToken, ValueTask<SideEffectResult>> _handler;

            internal DelegateExecutor(Func<SideEffectRequest, CancellationToken, ValueTask<SideEffectResult>> handler)
            {
                _handler = handler;
            }

            public ValueTask<SideEffectResult> ExecuteAsync(SideEffectRequest request, CancellationToken cancellationToken) => _handler(request, cancellationToken);
        }
    }

    public sealed class InvocationOptions
    {
        public string? CorrelationId { get; set; }

        public string? Source { get; set; }
    }

    public sealed class OperationResult
    {
        internal OperationResult(OperationId operationId, string nodeId, string capability, long submittedTick, long completedTick, OutcomeKind outcome, string? reason, IReadOnlyDictionary<string, StateValue> outputs, ContentHash semanticHash)
        {
            OperationId = operationId;
            NodeId = nodeId;
            Capability = capability;
            SubmittedTick = submittedTick;
            CompletedTick = completedTick;
            Outcome = outcome;
            Reason = reason;
            Outputs = outputs;
            SemanticHash = semanticHash;
        }

        public OperationId OperationId { get; }

        public string NodeId { get; }

        public string Capability { get; }

        public long SubmittedTick { get; }

        public long CompletedTick { get; }

        public OutcomeKind Outcome { get; }

        public string? Reason { get; }

        public IReadOnlyDictionary<string, StateValue> Outputs { get; }

        public ContentHash SemanticHash { get; }
    }

    public sealed class TickResult
    {
        internal TickResult(long tick, int dispatched, int completed)
        {
            Tick = tick;
            Dispatched = dispatched;
            Completed = completed;
        }

        public long Tick { get; }

        public int Dispatched { get; }

        public int Completed { get; }
    }
}
