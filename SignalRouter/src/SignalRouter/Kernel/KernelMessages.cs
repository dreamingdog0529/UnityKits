using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal abstract class ControlMessage { }

    internal sealed class CancelMessage : ControlMessage
    {
        internal CancelMessage(OperationId operationId)
        {
            OperationId = operationId;
        }

        internal OperationId OperationId { get; }
    }

    internal sealed class FenceMessage : ControlMessage
    {
        internal FenceMessage(OperationId operationId)
        {
            OperationId = operationId;
        }

        internal OperationId OperationId { get; }
    }

    internal sealed class CompletionMessage : ControlMessage
    {
        internal CompletionMessage(SideEffectCompletion completion)
        {
            Completion = completion;
        }

        internal SideEffectCompletion Completion { get; }
    }

    internal sealed class ObservedExternalMessage : ControlMessage
    {
        internal ObservedExternalMessage(ObservedExternalReport report)
        {
            Report = report;
        }

        internal ObservedExternalReport Report { get; }
    }

    internal sealed class RegistrationMessage : ControlMessage
    {
        internal enum Operation
        {
            Register,
            Unregister,
            UpdateAttributes,
            SetAvailability,
        }

        internal RegistrationMessage(Operation kind, NodeRegistration? registration, NodeId node, ImmutableArray<NodeAttribute>? updates, CapabilityId capability, bool available, IRegistrationObserver? observer)
        {
            Kind = kind;
            Registration = registration;
            Node = node;
            Updates = updates;
            Capability = capability;
            Available = available;
            Observer = observer;
        }

        internal Operation Kind { get; }

        internal NodeRegistration? Registration { get; }

        internal NodeId Node { get; }

        internal ImmutableArray<NodeAttribute>? Updates { get; }

        internal CapabilityId Capability { get; }

        internal bool Available { get; }

        internal IRegistrationObserver? Observer { get; }
    }

    internal sealed class ArmWaitMessage : ControlMessage
    {
        internal ArmWaitMessage(OperationId operation, RecordedPredicateDescriptor predicate, PredicateDefinition definition, Principal principal, long timeoutAtLogicalTime, IWaitObserver observer)
        {
            Operation = operation;
            Predicate = predicate;
            Definition = definition;
            Principal = principal;
            TimeoutAtLogicalTime = timeoutAtLogicalTime;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal PredicateDefinition Definition { get; }

        internal RecordedPredicateDescriptor Predicate { get; }

        internal Principal Principal { get; }

        internal long TimeoutAtLogicalTime { get; }

        internal IWaitObserver Observer { get; }
    }

    internal sealed class CancelWaitMessage : ControlMessage
    {
        internal CancelWaitMessage(OperationId operation)
        {
            Operation = operation;
        }

        internal OperationId Operation { get; }
    }

    internal sealed class AssertionMessage : ControlMessage
    {
        internal AssertionMessage(AssertionBatch batch)
        {
            Batch = batch;
        }

        internal AssertionBatch Batch { get; }
    }

    internal sealed class GateMessage : ControlMessage
    {
        internal GateMessage(string? holder, bool acquire)
        {
            Holder = holder;
            Acquire = acquire;
        }

        internal string? Holder { get; }

        internal bool Acquire { get; }
    }

    internal sealed class TeardownMessage : ControlMessage { }

    internal sealed class SnapshotRequestMessage : ControlMessage
    {
        internal SnapshotRequestMessage(OperationId operation, string viewId, string viewVersion, Principal principal, string scope, ISnapshotObserver observer)
        {
            Operation = operation;
            ViewId = viewId;
            ViewVersion = viewVersion;
            Principal = principal;
            Scope = scope;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal string ViewId { get; }

        internal string ViewVersion { get; }

        internal Principal Principal { get; }

        internal string Scope { get; }

        internal ISnapshotObserver Observer { get; }
    }

    internal sealed class ReleaseSnapshotMessage : ControlMessage
    {
        internal ReleaseSnapshotMessage(OperationId operation)
        {
            Operation = operation;
        }

        internal OperationId Operation { get; }
    }

    internal sealed class SourcePublicationMessage
    {
        internal SourcePublicationMessage(SourcePublication publication, int approximateBytes)
        {
            Publication = publication;
            ApproximateBytes = approximateBytes;
        }

        internal SourcePublication Publication { get; }

        internal int ApproximateBytes { get; }
    }

    internal sealed class OpenRecordingMessage : ControlMessage
    {
        internal OpenRecordingMessage(OperationId operation, RecordingOpenRequest request, IRecordingObserver? observer)
        {
            Operation = operation;
            Request = request;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal RecordingOpenRequest Request { get; }

        internal IRecordingObserver? Observer { get; }
    }

    internal sealed class CloseRecordingMessage : ControlMessage
    {
        internal CloseRecordingMessage(OperationId operation, IRecordingObserver? observer)
        {
            Operation = operation;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal IRecordingObserver? Observer { get; }
    }

    internal sealed class SubmissionMessage
    {
        internal SubmissionMessage(InvocationRequest request, OperationId operationId, bool humanPriority)
        {
            Request = request;
            OperationId = operationId;
            HumanPriority = humanPriority;
        }

        internal InvocationRequest Request { get; }

        internal OperationId OperationId { get; }

        internal bool HumanPriority { get; }

        internal bool CancelRequested { get; set; }
    }
}
