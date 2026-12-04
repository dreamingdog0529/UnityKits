using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public static class SampleWorld
    {
        public const string AgentDomain = "agent-domain";

        public const string HumanDomain = "human-domain";

        public const string RecordDomain = "record-domain";

        public static readonly Principal Agent = new Principal(Principal.WellKnownKinds.AgentSession, "sample-agent");

        public static readonly Principal Human = new Principal(Principal.WellKnownKinds.LocalUser, "sample-user");

        public const string ButtonKey = "sample-button";

        public static readonly CapabilityId SlowInvoke = new CapabilityId("sample.invoke-slow");

        public const string CounterSource = "sample-counter";

        public static readonly RecordedPredicateDescriptor CountAtLeastOne = new RecordedPredicateDescriptor("sample-count-ge-1", ContractGrammar.DefaultVersion);

        public static readonly RecordedPredicateDescriptor CountAtLeastTwo = new RecordedPredicateDescriptor("sample-count-ge-2", ContractGrammar.DefaultVersion);

        public const string RecordView = "sample-record";

        public const string RedactionPolicy = "sample-redaction";

        public const string ManagedInputClass = "sample-managed-input";

        public const string ObservedInputClass = "sample-observed-input";

        public static byte[] RedactionKey => new byte[] { 0x53, 0x52, 0x55, 0x31 };

        public static PredicateDefinition CountPredicate(long threshold) => new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/sample-counter/count"), ComparisonOperator.Ge, PredicateOperand.Of(threshold))) }));

        public static ReplayComparisonProfile RecordingProfile() => new ReplayComparisonProfile("sample-strict", ContractGrammar.DefaultVersion, RecordView, ContractGrammar.DefaultVersion, ViewContractDescriptor.RootScope, RedactionPolicy, ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: false, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<string>.Empty);

        public static AdapterDescriptor Descriptor => new AdapterDescriptor("unity-adapter", ContractGrammar.DefaultVersion, ImmutableArray.CreateRange(new[] { FramePhase.Update, FramePhase.LateUpdate }), FramePhase.LateUpdate, ImmutableArray.CreateRange(new[] { new CapabilityProfileSupport(UiCapabilities.Invoke, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(UiCapabilities.SetValue, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(UiCapabilities.Close, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(SlowInvoke, ImmutableArray.CreateRange(new[] { UiCapabilities.FrameCommittedProfile })) }), syncExecutionBoundMilliseconds: 5, ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(UiCapabilities.AppliedProfile, maxFrames: 1), new CompletionLatencyBound(UiCapabilities.FrameCommittedProfile, maxFrames: 4) }), ImmutableArray.CreateRange(new[] { new InputClassification(ManagedInputClass, InputClass.Managed), new InputClassification(ObservedInputClass, InputClass.Observed) }));
    }
}
