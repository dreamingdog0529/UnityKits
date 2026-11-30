using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Replay;

namespace SignalRouter.Tck
{
    public interface ITckHarnessFactory
    {
        ITckHarness Create();
    }

    public interface ITckHarness
    {
        KernelRuntime Runtime { get; }

        AdapterDescriptor Descriptor { get; }

        Principal AgentPrincipal { get; }

        Principal HumanPrincipal { get; }

        SecurityDomainId AgentDomain { get; }

        AuthorKey VisibleTargetKey { get; }

        CapabilityContractRef MutatingCapability { get; }

        CapabilityContractRef SlowCapability { get; }

        StateSourceKey RevisionBoundSource { get; }

        PredicateContractRef CountAtLeastOne { get; }

        PredicateContractRef CountAtLeastTwo { get; }

        LogicalTime LogicalNow { get; }

        void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman);

        void SimulateExternalMutation();

        PublicationAnswer PublishCount(long count);

        PublicationAnswer PublishUndeclaredField();

        int DriveFrames(int frames);

        // ハーネスのランタイムは記録できるものでなければなりません。永続化する証拠の
        // コーディネーターと、正規状態のコーデックと、下のプロファイルが名前を挙げる
        // 登録済みのレコードビューを使って作ります。

        ReplayComparisonProfile RecordingProfile { get; }

        byte[] RedactionKey { get; }

        PredicateDefinition DefinitionOf(PredicateContractRef predicate);

        byte[] ReadArtifact(OperationId recording);

        IReplayEnvironmentFactory ReplayEnvironments { get; }

        void TearDown();
    }
}
