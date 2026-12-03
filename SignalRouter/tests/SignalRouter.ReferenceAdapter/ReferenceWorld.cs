using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public static class ReferenceWorld
    {
        public static readonly SecurityDomainId AgentDomain = new SecurityDomainId("agent-domain");

        public static readonly SecurityDomainId HumanDomain = new SecurityDomainId("human-domain");

        public static readonly SecurityDomainId RecordDomain = new SecurityDomainId("record-domain");

        public static readonly Principal Agent = new Principal(Principal.WellKnownKinds.AgentSession, "tck-agent");

        public static readonly Principal Human = new Principal(Principal.WellKnownKinds.LocalUser, "tck-user");

        public static readonly AuthorKey TargetKey = new AuthorKey("tck-target");

        public static readonly CapabilityRef SetLabel = new CapabilityRef(new CapabilityId("SetLabel"), new ContractVersion(1, 0));

        public static readonly CapabilityRef SlowSetLabel = new CapabilityRef(new CapabilityId("SlowSetLabel"), new ContractVersion(1, 0));

        public static readonly CompletionProfileRef AppliedProfile = new CompletionProfileRef(new CompletionProfileId("Applied"), new ContractVersion(1, 0));

        public static readonly CompletionProfileRef FrameCommittedProfile = new CompletionProfileRef(new CompletionProfileId("FrameCommitted"), new ContractVersion(1, 0));

        public static readonly StateSourceKey CounterSource = new StateSourceKey("tck-counter");

        public static readonly RecordedPredicateRef CountAtLeastOne = new RecordedPredicateRef(new RecordedPredicateId("tck-count-ge-1"), new ContractVersion(1, 0));

        public static readonly RecordedPredicateRef CountAtLeastTwo = new RecordedPredicateRef(new RecordedPredicateId("tck-count-ge-2"), new ContractVersion(1, 0));

        public const string ManagedInputClass = "synthetic-click";

        public const string ObservedInputClass = "external-scene-mutation";

        public static readonly ViewContractRef RecordView = new ViewContractRef(new ViewContractId("reference-record"), new ContractVersion(1, 0));

        public static readonly RedactionPolicyId RedactionPolicy = new RedactionPolicyId("reference-redaction");

        public static byte[] RedactionKey => new byte[] { 0x52, 0x65, 0x66, 0x41 };

        public static PredicateDefinition CountPredicate(long threshold) => new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/tck-counter/count"), ComparisonOperator.Ge, PredicateOperand.Of(threshold))) }));

        public static ReplayComparisonProfile RecordingProfile() => new ReplayComparisonProfile(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("reference-strict"), new ContractVersion(1, 0)), RecordView, "root", RedactionPolicy, ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: false, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<ContractVersion>.Empty);

        public static AdapterDescriptor Descriptor => new AdapterDescriptor("reference-adapter", new ContractVersion(1, 0), ImmutableArray.CreateRange(new[] { FramePhase.Update, FramePhase.LateUpdate }), FramePhase.LateUpdate, ImmutableArray.CreateRange(new[] { new CapabilityProfileSupport(SetLabel, ImmutableArray.CreateRange(new[] { AppliedProfile })), new CapabilityProfileSupport(SlowSetLabel, ImmutableArray.CreateRange(new[] { FrameCommittedProfile })) }), syncExecutionBoundMilliseconds: 5, ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(AppliedProfile, maxFrames: 1), new CompletionLatencyBound(FrameCommittedProfile, maxFrames: 4) }), ImmutableArray.CreateRange(new[] { new InputClassification(ManagedInputClass, InputClass.Managed), new InputClassification(ObservedInputClass, InputClass.Observed) }));
    }
}
