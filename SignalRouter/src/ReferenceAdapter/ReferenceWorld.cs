using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.ReferenceAdapter
{
    public static class ReferenceWorld
    {
        public static readonly SecurityDomainId AgentDomain = new SecurityDomainId("agent-domain");

        public static readonly SecurityDomainId HumanDomain = new SecurityDomainId("human-domain");

        public static readonly SecurityDomainId RecordDomain = new SecurityDomainId(
            "record-domain"
        );

        public static readonly Principal Agent = new Principal(
            Principal.WellKnownKinds.AgentSession,
            "tck-agent"
        );

        public static readonly Principal Human = new Principal(
            Principal.WellKnownKinds.LocalUser,
            "tck-user"
        );

        public static readonly AuthorKey TargetKey = new AuthorKey("tck-target");

        public static readonly CapabilityContractRef SetLabel = new CapabilityContractRef(
            new CapabilityContractId("SetLabel"),
            new ContractVersion(1, 0)
        );

        public static readonly CapabilityContractRef SlowSetLabel = new CapabilityContractRef(
            new CapabilityContractId("SlowSetLabel"),
            new ContractVersion(1, 0)
        );

        public static readonly CompletionProfileRef AppliedProfile = new CompletionProfileRef(
            new CompletionProfileId("Applied"),
            new ContractVersion(1, 0)
        );

        public static readonly CompletionProfileRef FrameCommittedProfile =
            new CompletionProfileRef(
                new CompletionProfileId("FrameCommitted"),
                new ContractVersion(1, 0)
            );

        public static readonly StateSourceKey CounterSource = new StateSourceKey("tck-counter");

        public static readonly PredicateContractRef CountAtLeastOne = new PredicateContractRef(
            new PredicateContractId("tck-count-ge-1"),
            new ContractVersion(1, 0)
        );

        public static readonly PredicateContractRef CountAtLeastTwo = new PredicateContractRef(
            new PredicateContractId("tck-count-ge-2"),
            new ContractVersion(1, 0)
        );

        public const string ManagedInputClass = "synthetic-click";

        public const string ObservedInputClass = "external-scene-mutation";

        public static readonly ViewContractRef RecordView = new ViewContractRef(
            new ViewContractId("reference-record"),
            new ContractVersion(1, 0)
        );

        public static readonly RedactionPolicyId RedactionPolicy = new RedactionPolicyId(
            "reference-redaction"
        );

        public static byte[] RedactionKey => new byte[] { 0x52, 0x65, 0x66, 0x41 };

        public static PredicateDefinition CountPredicate(long threshold) =>
            new PredicateDefinition(
                ValueArray<PredicateClause>.From(
                    new[]
                    {
                        new PredicateClause(
                            new ClauseId("c0"),
                            new ComparisonExpression(
                                new FieldPath("sources/tck-counter/count"),
                                ComparisonOperator.Ge,
                                PredicateOperand.Of(threshold)
                            )
                        ),
                    }
                )
            );

        public static ReplayComparisonProfile RecordingProfile() =>
            new ReplayComparisonProfile(
                new ReplayComparisonProfileRef(
                    new ReplayComparisonProfileId("reference-strict"),
                    new ContractVersion(1, 0)
                ),
                RecordView,
                "root",
                RedactionPolicy,
                ReplayComparisonProfile.MatchByAuthorKey,
                ValueArray<ComparedNodeRule>.Empty,
                ValueArray<ComparedSourceRule>.Empty,
                ValueArray<ItemKeyRule>.Empty,
                ValueArray<CollectionRule>.Empty,
                ValueArray<NormalizationRule>.Empty,
                requireCompleteForScope: false,
                ValueArray<ExtensionPolicy>.Empty,
                ValueArray<ContractVersion>.Empty
            );

        public static AdapterDescriptor Descriptor =>
            new AdapterDescriptor(
                "reference-adapter",
                new ContractVersion(1, 0),
                ValueArray<FramePhase>.From(new[] { FramePhase.Update, FramePhase.LateUpdate }),
                FramePhase.LateUpdate,
                ValueArray<CapabilityProfileSupport>.From(
                    new[]
                    {
                        new CapabilityProfileSupport(
                            SetLabel,
                            ValueArray<CompletionProfileRef>.From(new[] { AppliedProfile })
                        ),
                        new CapabilityProfileSupport(
                            SlowSetLabel,
                            ValueArray<CompletionProfileRef>.From(new[] { FrameCommittedProfile })
                        ),
                    }
                ),
                syncExecutionBoundMilliseconds: 5,
                ValueArray<CompletionLatencyBound>.From(
                    new[]
                    {
                        new CompletionLatencyBound(AppliedProfile, maxFrames: 1),
                        new CompletionLatencyBound(FrameCommittedProfile, maxFrames: 4),
                    }
                ),
                ValueArray<InputClassification>.From(
                    new[]
                    {
                        new InputClassification(ManagedInputClass, InputClass.Managed),
                        new InputClassification(ObservedInputClass, InputClass.Observed),
                    }
                )
            );
    }
}
