using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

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

        CapabilityRef MutatingCapability { get; }

        CapabilityRef SlowCapability { get; }

        StateSourceKey RevisionBoundSource { get; }

        RecordedPredicateRef CountAtLeastOne { get; }

        RecordedPredicateRef CountAtLeastTwo { get; }

        LogicalTime LogicalNow { get; }

        void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman);

        void SimulateExternalMutation();

        PublicationAnswer PublishCount(long count);

        PublicationAnswer PublishUndeclaredField();

        int DriveFrames(int frames);

        ReplayComparisonProfile RecordingProfile { get; }

        byte[] RedactionKey { get; }

        PredicateDefinition DefinitionOf(RecordedPredicateRef predicate);

        byte[] ReadArtifact(OperationId recording);

        IReplayEnvironmentFactory ReplayEnvironments { get; }

        void TearDown();
    }
}
