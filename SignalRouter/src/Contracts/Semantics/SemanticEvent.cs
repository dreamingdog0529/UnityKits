using System;

namespace SignalRouter.Contracts
{
    public enum EventCausationKind
    {
        None,
        Request,
        External,
    }

    public readonly struct EventCausation : IEquatable<EventCausation>
    {
        private readonly RequestId _request;
        private readonly string? _externalHint;

        private EventCausation(EventCausationKind kind, RequestId request, string? externalHint)
        {
            Kind = kind;
            this._request = request;
            this._externalHint = externalHint;
        }

        public static EventCausation None =>
            new EventCausation(EventCausationKind.None, default, null);

        public static EventCausation OfRequest(RequestId request)
        {
            if (request.IsDefault)
            {
                throw new ArgumentException(
                    "Causation requires a non-default RequestId.",
                    nameof(request)
                );
            }

            return new EventCausation(EventCausationKind.Request, request, null);
        }

        public static EventCausation OfExternal(string hint)
        {
            return new EventCausation(
                EventCausationKind.External,
                default,
                ContractGrammar.ValidateIdentifier(hint, nameof(hint))
            );
        }

        public EventCausationKind Kind { get; }

        public RequestId Request =>
            Kind == EventCausationKind.Request
                ? _request
                : throw new InvalidOperationException(
                    "Only request causation carries a RequestId."
                );

        public string ExternalHint =>
            Kind == EventCausationKind.External
                ? _externalHint!
                : throw new InvalidOperationException("Only external causation carries a hint.");

        public bool Equals(EventCausation other) =>
            Kind == other.Kind
            && _request.Equals(other._request)
            && string.Equals(_externalHint, other._externalHint, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventCausation other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _request.GetHashCode());
            return ContractGrammar.CombineHashes(
                hash,
                _externalHint == null ? 0 : StringComparer.Ordinal.GetHashCode(_externalHint)
            );
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case EventCausationKind.Request:
                    return $"request:{_request}";
                case EventCausationKind.External:
                    return $"external:{_externalHint}";
                default:
                    return "none";
            }
        }

        public static bool operator ==(EventCausation left, EventCausation right) =>
            left.Equals(right);

        public static bool operator !=(EventCausation left, EventCausation right) =>
            !left.Equals(right);
    }

    public readonly struct EventKind : IEquatable<EventKind>
    {
        private readonly string? _value;

        public EventKind(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        // 予約された種別は一度だけ検証してキャッシュします。出す側はどこもこれを読みます。
        // 新しいインスタンスを作るプロパティだと、アクセスのたびにコード文法の走査を
        // やり直してしまうからです (performance-track finding A7)。
        private static readonly EventKind _admittedKind = new EventKind("Admitted");
        private static readonly EventKind _stateTransitionKind = new EventKind("StateTransition");
        private static readonly EventKind _effectPermittedKind = new EventKind("EffectPermitted");
        private static readonly EventKind _effectFenceReachedKind = new EventKind(
            "EffectFenceReached"
        );
        private static readonly EventKind _terminalCommittedKind = new EventKind(
            "TerminalCommitted"
        );
        private static readonly EventKind _sourcePublicationAdoptedKind = new EventKind(
            "SourcePublicationAdopted"
        );
        private static readonly EventKind _predicateArmedKind = new EventKind("PredicateArmed");
        private static readonly EventKind _predicateResolvedKind = new EventKind(
            "PredicateResolved"
        );
        private static readonly EventKind _assertionEvaluatedKind = new EventKind(
            "AssertionEvaluated"
        );
        private static readonly EventKind _humanIntentBlockedKind = new EventKind(
            "HumanIntentBlocked"
        );
        private static readonly EventKind _contaminationObservedKind = new EventKind(
            "ContaminationObserved"
        );
        private static readonly EventKind _incarnationLifecycleKind = new EventKind(
            "IncarnationLifecycle"
        );
        private static readonly EventKind _traceGapKind = new EventKind("TraceGap");

        public static EventKind Admitted => _admittedKind;

        public static EventKind StateTransition => _stateTransitionKind;

        public static EventKind EffectPermitted => _effectPermittedKind;

        public static EventKind EffectFenceReached => _effectFenceReachedKind;

        public static EventKind TerminalCommitted => _terminalCommittedKind;

        public static EventKind SourcePublicationAdopted => _sourcePublicationAdoptedKind;

        public static EventKind PredicateArmed => _predicateArmedKind;

        public static EventKind PredicateResolved => _predicateResolvedKind;

        public static EventKind AssertionEvaluated => _assertionEvaluatedKind;

        public static EventKind HumanIntentBlocked => _humanIntentBlockedKind;

        public static EventKind ContaminationObserved => _contaminationObservedKind;

        public static EventKind IncarnationLifecycle => _incarnationLifecycleKind;

        public static EventKind TraceGap => _traceGapKind;

        public bool IsDefault => _value == null;

        public string Value =>
            _value ?? throw new InvalidOperationException("A default EventKind carries no value.");

        public bool Equals(EventKind other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventKind other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(EventKind left, EventKind right) => left.Equals(right);

        public static bool operator !=(EventKind left, EventKind right) => !left.Equals(right);
    }

    public sealed class SemanticEvent
    {
        public SemanticEvent(
            EventKind kind,
            RuntimeIncarnationId incarnation,
            EventCausation causation,
            RequestId? request = null,
            OperationId? operation = null,
            LogicalOrder? order = null,
            SourceRevision? revision = null,
            string? detailCode = null
        )
        {
            if (kind.IsDefault)
            {
                throw new ArgumentException("Event requires a non-default kind.", nameof(kind));
            }

            if (incarnation.IsDefault)
            {
                throw new ArgumentException(
                    "Event requires a non-default incarnation.",
                    nameof(incarnation)
                );
            }

            if (request.HasValue && request.Value.IsDefault)
            {
                throw new ArgumentException(
                    "A present RequestId must be non-default.",
                    nameof(request)
                );
            }

            if (operation.HasValue && operation.Value.IsDefault)
            {
                throw new ArgumentException(
                    "A present OperationId must be non-default.",
                    nameof(operation)
                );
            }

            if (detailCode != null)
            {
                ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
            }

            Kind = kind;
            Incarnation = incarnation;
            Causation = causation;
            Request = request;
            Operation = operation;
            Order = order;
            Revision = revision;
            DetailCode = detailCode;
        }

        public EventKind Kind { get; }

        public RuntimeIncarnationId Incarnation { get; }

        public EventCausation Causation { get; }

        public RequestId? Request { get; }

        public OperationId? Operation { get; }

        public LogicalOrder? Order { get; }

        public SourceRevision? Revision { get; }

        public string? DetailCode { get; }

        public override string ToString() => $"{Kind}({Causation})";
    }
}
