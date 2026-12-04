using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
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
        SignalRouterKernel Kernel { get; }

        AdapterDescriptor Descriptor { get; }

        Principal AgentPrincipal { get; }

        Principal HumanPrincipal { get; }

        string AgentDomain { get; }

        string VisibleTargetKey { get; }

        CapabilityId MutatingCapability { get; }

        CapabilityId SlowCapability { get; }

        string RevisionBoundSource { get; }

        RecordedPredicateDescriptor CountAtLeastOne { get; }

        RecordedPredicateDescriptor CountAtLeastTwo { get; }

        LogicalTime LogicalNow { get; }

        void SimulateManagedInput(OperationId operationId, ISubmissionObserver observer, bool asHuman);

        void SimulateExternalMutation();

        PublicationAnswer PublishCount(long count);

        PublicationAnswer PublishUndeclaredField();

        int DriveFrames(int frames);

        ReplayComparisonProfile RecordingProfile { get; }

        byte[] RedactionKey { get; }

        PredicateDefinition DefinitionOf(RecordedPredicateDescriptor predicate);

        byte[] ReadSession(OperationId recording);

        IReplayEnvironmentFactory ReplayEnvironments { get; }

        void TearDown();
    }
}
