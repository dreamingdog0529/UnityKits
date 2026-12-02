using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.SignalRouter.Tck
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

        ReplayComparisonProfile RecordingProfile { get; }

        byte[] RedactionKey { get; }

        PredicateDefinition DefinitionOf(PredicateContractRef predicate);

        byte[] ReadArtifact(OperationId recording);

        IReplayEnvironmentFactory ReplayEnvironments { get; }

        void TearDown();
    }
}
