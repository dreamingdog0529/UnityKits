using System;

namespace UnityKits.SignalRouter
{
    public enum EventCausationKind
    {
        None,
        Operation,
        External,
    }

    public readonly struct EventCausation : IEquatable<EventCausation>
    {
        private readonly OperationId _operation;
        private readonly string? _externalHint;

        private EventCausation(EventCausationKind kind, OperationId operation, string? externalHint)
        {
            Kind = kind;
            _operation = operation;
            _externalHint = externalHint;
        }

        public static EventCausation None => new EventCausation(EventCausationKind.None, default, null);

        public static EventCausation OfOperation(OperationId operation)
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException("Causation requires a non-default OperationId.", nameof(operation));
            }

            return new EventCausation(EventCausationKind.Operation, operation, null);
        }

        public static EventCausation OfExternal(string hint)
        {
            return new EventCausation(EventCausationKind.External, default, ContractGrammar.ValidateIdentifier(hint, nameof(hint)));
        }

        public EventCausationKind Kind { get; }

        public OperationId Operation => Kind == EventCausationKind.Operation ? _operation : throw new InvalidOperationException("Only operation causation carries an OperationId.");

        public string ExternalHint => Kind == EventCausationKind.External ? _externalHint! : throw new InvalidOperationException("Only external causation carries a hint.");

        public bool Equals(EventCausation other) => Kind == other.Kind && _operation.Equals(other._operation) && string.Equals(_externalHint, other._externalHint, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventCausation other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _operation.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _externalHint == null ? 0 : StringComparer.Ordinal.GetHashCode(_externalHint));
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case EventCausationKind.Operation:
                    return $"operation:{_operation}";
                case EventCausationKind.External:
                    return $"external:{_externalHint}";
                default:
                    return "none";
            }
        }

        public static bool operator ==(EventCausation left, EventCausation right) => left.Equals(right);

        public static bool operator !=(EventCausation left, EventCausation right) => !left.Equals(right);
    }

    public readonly struct EventKind : IEquatable<EventKind>
    {
        private readonly string? _value;

        public EventKind(string value)
        {
            _value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        // 予約された種別は一度だけ検証してキャッシュする。新しいインスタンスを作るプロパティにすると、アクセスのたびにコード文法の走査をやり直すため
        private static readonly EventKind _admittedKind = new EventKind("Admitted");
        private static readonly EventKind _stateTransitionKind = new EventKind("StateTransition");
        private static readonly EventKind _sideEffectDispatchedKind = new EventKind("SideEffectDispatched");
        private static readonly EventKind _sideEffectFenceReachedKind = new EventKind("SideEffectFenceReached");
        private static readonly EventKind _terminalCommittedKind = new EventKind("TerminalCommitted");
        private static readonly EventKind _sourcePublicationAdoptedKind = new EventKind("SourcePublicationAdopted");
        private static readonly EventKind _predicateArmedKind = new EventKind("PredicateArmed");
        private static readonly EventKind _predicateResolvedKind = new EventKind("PredicateResolved");
        private static readonly EventKind _assertionEvaluatedKind = new EventKind("AssertionEvaluated");
        private static readonly EventKind _humanIntentBlockedKind = new EventKind("HumanIntentBlocked");
        private static readonly EventKind _contaminationObservedKind = new EventKind("ContaminationObserved");
        private static readonly EventKind _instanceLifecycleKind = new EventKind("InstanceLifecycle");
        private static readonly EventKind _traceGapKind = new EventKind("TraceGap");

        public static EventKind Admitted => _admittedKind;

        public static EventKind StateTransition => _stateTransitionKind;

        public static EventKind SideEffectDispatched => _sideEffectDispatchedKind;

        public static EventKind SideEffectFenceReached => _sideEffectFenceReachedKind;

        public static EventKind TerminalCommitted => _terminalCommittedKind;

        public static EventKind SourcePublicationAdopted => _sourcePublicationAdoptedKind;

        public static EventKind PredicateArmed => _predicateArmedKind;

        public static EventKind PredicateResolved => _predicateResolvedKind;

        public static EventKind AssertionEvaluated => _assertionEvaluatedKind;

        public static EventKind HumanIntentBlocked => _humanIntentBlockedKind;

        public static EventKind ContaminationObserved => _contaminationObservedKind;

        public static EventKind InstanceLifecycle => _instanceLifecycleKind;

        public static EventKind TraceGap => _traceGapKind;

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default EventKind carries no value.");

        public bool Equals(EventKind other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventKind other && Equals(other);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(EventKind left, EventKind right) => left.Equals(right);

        public static bool operator !=(EventKind left, EventKind right) => !left.Equals(right);
    }

    public sealed class SemanticEvent
    {
        public SemanticEvent(EventKind kind, string instanceId, EventCausation causation, OperationId? operation = null, long? logicalOrder = null, long? revision = null, string? detailCode = null)
        {
            if (kind.IsDefault)
            {
                throw new ArgumentException("Event requires a non-default kind.", nameof(kind));
            }

            InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));

            if (operation.HasValue && operation.Value.IsDefault)
            {
                throw new ArgumentException("A present OperationId must be non-default.", nameof(operation));
            }

            if (detailCode != null)
            {
                ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
            }

            Kind = kind;
            Causation = causation;
            Operation = operation;
            LogicalOrder = logicalOrder;
            Revision = revision;
            DetailCode = detailCode;
        }

        public EventKind Kind { get; }

        public string InstanceId { get; }

        public EventCausation Causation { get; }

        public OperationId? Operation { get; }

        public long? LogicalOrder { get; }

        public long? Revision { get; }

        public string? DetailCode { get; }

        public override string ToString() => $"{Kind}({Causation})";
    }
}
