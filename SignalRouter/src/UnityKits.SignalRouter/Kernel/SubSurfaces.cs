using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter
{
    public interface IRegistry
    {
        void RegisterCapability(CapabilityDescriptor descriptor);

        NodeId RegisterNode(NodeDescriptor descriptor);

        NodeId RegisterNode(NodeRegistration registration);

        void RegisterNode(NodeRegistration registration, IRegistrationObserver? observer);

        void UnregisterNode(NodeId node, IRegistrationObserver? observer = null);

        void UpdateAttributes(NodeId node, ImmutableArray<NodeAttribute> updates, IRegistrationObserver? observer = null);

        void SetCapabilityAvailability(NodeId node, CapabilityId capability, bool available, IRegistrationObserver? observer = null);

        void RegisterStateSource(StateSourceRegistration registration);

        void RegisterViewContract(ViewContractDescriptor descriptor);

        IReadOnlyList<ObservedNode> GetNodes();

        bool TryGetNode(NodeId nodeId, out ObservedNode? node);

        IReadOnlyCollection<CapabilityDescriptor> Capabilities { get; }

        IReadOnlyList<StateSourceRegistration> StateSources { get; }
    }

    public interface IRecordingController
    {
        bool IsRecording { get; }

        OperationId Start(RecordingOpenRequest request, IRecordingObserver? observer = null);

        OperationId Start(string? scope = null, IRecordingObserver? observer = null);

        void Stop(OperationId recording, IRecordingObserver? observer = null);

        void Stop(IRecordingObserver? observer = null);

        RecordedObservation? CaptureObservation(string viewId, string scope = ViewContractDescriptor.RootScope, long? expectedRevision = null, string viewVersion = ContractGrammar.DefaultVersion);

        bool CanAddress { get; }

        bool RecordViewIsRevisionPure { get; }

        bool TryCaptureView(string viewId, string viewVersion, string scope, long? expectedBasis, out RecordedObservation? observation, out bool basisMismatch);

        LeaseAnswer TryLease(RecordedObservation observation, OperationId recording);

        bool TryGetAfterObservation(OperationId operationId, out RecordedObservation? observation);

        RecordingCatalog SnapshotCatalog(ImmutableArray<RecordedPredicateDescriptor> recordedPredicates);

        void ReleaseLease(Digest contentDigest, OperationId recording);

        void ReleaseRecording(OperationId recording);
    }

    public interface IDiagnostics
    {
        KernelTraceRing Trace { get; }

        TimelineIndex Timeline { get; }
    }
}
