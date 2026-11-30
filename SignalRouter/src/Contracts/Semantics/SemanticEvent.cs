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
        private readonly RequestId request;
        private readonly string? externalHint;

        private EventCausation(EventCausationKind kind, RequestId request, string? externalHint)
        {
            Kind = kind;
            this.request = request;
            this.externalHint = externalHint;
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
                ? request
                : throw new InvalidOperationException(
                    "Only request causation carries a RequestId."
                );

        public string ExternalHint =>
            Kind == EventCausationKind.External
                ? externalHint!
                : throw new InvalidOperationException("Only external causation carries a hint.");

        public bool Equals(EventCausation other) =>
            Kind == other.Kind
            && request.Equals(other.request)
            && string.Equals(externalHint, other.externalHint, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventCausation other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, request.GetHashCode());
            return ContractGrammar.CombineHashes(
                hash,
                externalHint == null ? 0 : StringComparer.Ordinal.GetHashCode(externalHint)
            );
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case EventCausationKind.Request:
                    return $"request:{request}";
                case EventCausationKind.External:
                    return $"external:{externalHint}";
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
        private readonly string? value;

        public EventKind(string value)
        {
            this.value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        // 予約された種別は一度だけ検証してキャッシュします。出す側はどこもこれを読みます。
        // 新しいインスタンスを作るプロパティだと、アクセスのたびにコード文法の走査を
        // やり直してしまうからです (performance-track finding A7)。
        private static readonly EventKind AdmittedKind = new EventKind("Admitted");
        private static readonly EventKind StateTransitionKind = new EventKind("StateTransition");
        private static readonly EventKind EffectPermittedKind = new EventKind("EffectPermitted");
        private static readonly EventKind EffectFenceReachedKind = new EventKind(
            "EffectFenceReached"
        );
        private static readonly EventKind TerminalCommittedKind = new EventKind(
            "TerminalCommitted"
        );
        private static readonly EventKind SourcePublicationAdoptedKind = new EventKind(
            "SourcePublicationAdopted"
        );
        private static readonly EventKind PredicateArmedKind = new EventKind("PredicateArmed");
        private static readonly EventKind PredicateResolvedKind = new EventKind(
            "PredicateResolved"
        );
        private static readonly EventKind AssertionEvaluatedKind = new EventKind(
            "AssertionEvaluated"
        );
        private static readonly EventKind HumanIntentBlockedKind = new EventKind(
            "HumanIntentBlocked"
        );
        private static readonly EventKind ContaminationObservedKind = new EventKind(
            "ContaminationObserved"
        );
        private static readonly EventKind IncarnationLifecycleKind = new EventKind(
            "IncarnationLifecycle"
        );
        private static readonly EventKind TraceGapKind = new EventKind("TraceGap");

        public static EventKind Admitted => AdmittedKind;

        public static EventKind StateTransition => StateTransitionKind;

        public static EventKind EffectPermitted => EffectPermittedKind;

        public static EventKind EffectFenceReached => EffectFenceReachedKind;

        public static EventKind TerminalCommitted => TerminalCommittedKind;

        public static EventKind SourcePublicationAdopted => SourcePublicationAdoptedKind;

        public static EventKind PredicateArmed => PredicateArmedKind;

        public static EventKind PredicateResolved => PredicateResolvedKind;

        public static EventKind AssertionEvaluated => AssertionEvaluatedKind;

        public static EventKind HumanIntentBlocked => HumanIntentBlockedKind;

        public static EventKind ContaminationObserved => ContaminationObservedKind;

        public static EventKind IncarnationLifecycle => IncarnationLifecycleKind;

        public static EventKind TraceGap => TraceGapKind;

        public bool IsDefault => value == null;

        public string Value =>
            value ?? throw new InvalidOperationException("A default EventKind carries no value.");

        public bool Equals(EventKind other) =>
            string.Equals(value, other.value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is EventKind other && Equals(other);

        public override int GetHashCode() =>
            value == null ? 0 : StringComparer.Ordinal.GetHashCode(value);

        public override string ToString() => value ?? "(default)";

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
