using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public static class ReferenceWorld
    {
        public const string AgentDomain = "agent-domain";

        public const string HumanDomain = "human-domain";

        public const string RecordDomain = "record-domain";

        public static readonly Principal Agent = new Principal(Principal.WellKnownKinds.AgentSession, "tck-agent");

        public static readonly Principal Human = new Principal(Principal.WellKnownKinds.LocalUser, "tck-user");

        public const string TargetKey = "tck-target";

        public static readonly CapabilityId SetLabel = new CapabilityId("SetLabel");

        public static readonly CapabilityId SlowSetLabel = new CapabilityId("SlowSetLabel");

        public const string AppliedProfile = "Applied";

        public const string FrameCommittedProfile = "FrameCommitted";

        public const string CounterSource = "tck-counter";

        public static readonly RecordedPredicateDescriptor CountAtLeastOne = new RecordedPredicateDescriptor("tck-count-ge-1", ContractGrammar.DefaultVersion);

        public static readonly RecordedPredicateDescriptor CountAtLeastTwo = new RecordedPredicateDescriptor("tck-count-ge-2", ContractGrammar.DefaultVersion);

        public const string ManagedInputClass = "synthetic-click";

        public const string ObservedInputClass = "external-scene-mutation";

        public const string RecordView = "reference-record";

        public const string RedactionPolicy = "reference-redaction";

        public static byte[] RedactionKey => new byte[] { 0x52, 0x65, 0x66, 0x41 };

        public static PredicateDefinition CountPredicate(long threshold) =>
            new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/tck-counter/count"), ComparisonOperator.Ge, PredicateOperand.Of(threshold))) }));

        public static ReplayComparisonProfile RecordingProfile() =>
            new ReplayComparisonProfile(
                "reference-strict",
                ContractGrammar.DefaultVersion,
                RecordView,
                ContractGrammar.DefaultVersion,
                ViewContractDescriptor.RootScope,
                RedactionPolicy,
                ReplayComparisonProfile.MatchByAuthorKey,
                ImmutableArray<ComparedNodeRule>.Empty,
                ImmutableArray<ComparedSourceRule>.Empty,
                ImmutableArray<ItemKeyRule>.Empty,
                ImmutableArray<CollectionRule>.Empty,
                ImmutableArray<NormalizationRule>.Empty,
                requireCompleteForScope: false,
                ImmutableArray<ExtensionPolicy>.Empty,
                ImmutableArray<string>.Empty);

        public static AdapterDescriptor Descriptor =>
            new AdapterDescriptor(
                "reference-adapter",
                ContractGrammar.DefaultVersion,
                ImmutableArray.CreateRange(new[] { FramePhase.Update, FramePhase.LateUpdate }),
                FramePhase.LateUpdate,
                ImmutableArray.CreateRange(new[]
                {
                    new CapabilityProfileSupport(SetLabel, ImmutableArray.CreateRange(new[] { AppliedProfile })),
                    new CapabilityProfileSupport(SlowSetLabel, ImmutableArray.CreateRange(new[] { FrameCommittedProfile })),
                }),
                syncExecutionBoundMilliseconds: 5,
                ImmutableArray.CreateRange(new[]
                {
                    new CompletionLatencyBound(AppliedProfile, maxFrames: 1),
                    new CompletionLatencyBound(FrameCommittedProfile, maxFrames: 4),
                }),
                ImmutableArray.CreateRange(new[]
                {
                    new InputClassification(ManagedInputClass, InputClass.Managed),
                    new InputClassification(ObservedInputClass, InputClass.Observed),
                }));
    }
}
