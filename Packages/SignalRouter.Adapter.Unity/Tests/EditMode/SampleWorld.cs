using System.Collections.Immutable;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public static class SampleWorld
    {
        public static readonly SecurityDomainId AgentDomain = new SecurityDomainId("agent-domain");

        public static readonly SecurityDomainId HumanDomain = new SecurityDomainId("human-domain");

        public static readonly SecurityDomainId RecordDomain = new SecurityDomainId("record-domain");

        public static readonly Principal Agent = new Principal(Principal.WellKnownKinds.AgentSession, "sample-agent");

        public static readonly Principal Human = new Principal(Principal.WellKnownKinds.LocalUser, "sample-user");

        public static readonly AuthorKey ButtonKey = new AuthorKey("sample-button");

        public static readonly CapabilityContractRef SlowInvoke = new CapabilityContractRef(new CapabilityContractId("sample.invoke-slow"), UiCapabilities.ContractVersion10);

        public static readonly StateSourceKey CounterSource = new StateSourceKey("sample-counter");

        public static readonly PredicateContractRef CountAtLeastOne = new PredicateContractRef(new PredicateContractId("sample-count-ge-1"), UiCapabilities.ContractVersion10);

        public static readonly PredicateContractRef CountAtLeastTwo = new PredicateContractRef(new PredicateContractId("sample-count-ge-2"), UiCapabilities.ContractVersion10);

        public static readonly ViewContractRef RecordView = new ViewContractRef(new ViewContractId("sample-record"), UiCapabilities.ContractVersion10);

        public static readonly RedactionPolicyId RedactionPolicy = new RedactionPolicyId("sample-redaction");

        public const string ManagedInputClass = "sample-managed-input";

        public const string ObservedInputClass = "sample-observed-input";

        public static byte[] RedactionKey => new byte[] { 0x53, 0x52, 0x55, 0x31 };

        public static PredicateDefinition CountPredicate(long threshold) => new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/sample-counter/count"), ComparisonOperator.Ge, PredicateOperand.Of(threshold))) }));

        public static ReplayComparisonProfile RecordingProfile() => new ReplayComparisonProfile(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("sample-strict"), UiCapabilities.ContractVersion10), RecordView, "root", RedactionPolicy, ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: false, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<ContractVersion>.Empty);

        public static AdapterDescriptor Descriptor => new AdapterDescriptor("unity-adapter", UiCapabilities.ContractVersion10, ImmutableArray.CreateRange(new[] { FramePhase.Update, FramePhase.LateUpdate }), FramePhase.LateUpdate, ImmutableArray.CreateRange(new[] { new CapabilityProfileSupport(UiCapabilities.Invoke, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(UiCapabilities.SetValue, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(UiCapabilities.Close, ImmutableArray.CreateRange(new[] { UiCapabilities.AppliedProfile })), new CapabilityProfileSupport(SlowInvoke, ImmutableArray.CreateRange(new[] { UiCapabilities.FrameCommittedProfile })) }), syncExecutionBoundMilliseconds: 5, ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(UiCapabilities.AppliedProfile, maxFrames: 1), new CompletionLatencyBound(UiCapabilities.FrameCommittedProfile, maxFrames: 4) }), ImmutableArray.CreateRange(new[] { new InputClassification(ManagedInputClass, InputClass.Managed), new InputClassification(ObservedInputClass, InputClass.Observed) }));
    }
}
