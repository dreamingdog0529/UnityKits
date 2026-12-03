using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Kernel
{
    public interface IWaitObserver
    {
        void OnResolved(OperationId operation, PredicateResolution resolution);
    }

    public interface IAssertionObserver
    {
        void OnEvaluated(ImmutableArray<PredicateEvaluationResult> results);
    }

    public sealed class PredicateAssertion
    {
        public PredicateAssertion(RecordedPredicateRef predicate, PredicateDefinition definition)
        {
            if (predicate.IsDefault)
            {
                throw new ArgumentException("A non-default predicate is required.", nameof(predicate));
            }

            Predicate = predicate;
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public RecordedPredicateRef Predicate { get; }

        public PredicateDefinition Definition { get; }
    }

    public sealed class AssertionBatch
    {
        public AssertionBatch(ImmutableArray<PredicateAssertion> predicates, Principal principal, IAssertionObserver observer)
            : this(predicates, principal, observer, diagnosticOnly: false) { }

        public AssertionBatch(ImmutableArray<PredicateAssertion> predicates, Principal principal, IAssertionObserver observer, bool diagnosticOnly)
        {
            if (predicates == null)
            {
                throw new ArgumentNullException(nameof(predicates));
            }

            if (predicates.Length == 0)
            {
                throw new ArgumentException("A batch evaluates at least one predicate.", nameof(predicates));
            }

            Predicates = predicates;
            Principal = principal ?? throw new ArgumentNullException(nameof(principal));
            Observer = observer ?? throw new ArgumentNullException(nameof(observer));
            DiagnosticOnly = diagnosticOnly;
        }

        public ImmutableArray<PredicateAssertion> Predicates { get; }

        public Principal Principal { get; }

        public IAssertionObserver Observer { get; }

        public bool DiagnosticOnly { get; }
    }

    public interface IKernelControl
    {
        void RequestCancel(RequestId request);

        OperationId ArmWait(RecordedPredicateRef predicate, PredicateDefinition definition, Principal principal, long timeoutAtLogicalTime, IWaitObserver observer);

        void CancelWait(OperationId operation);

        void EvaluateAssertions(AssertionBatch batch);

        void AcquireExclusiveControl(SecurityDomainId holder);

        void ReleaseExclusiveControl();

        void TearDownIncarnation();

        OperationId RequestSnapshot(ViewContractRef view, Principal principal, string scope, ISnapshotObserver observer);

        void ReleaseSnapshot(OperationId operation);
    }

    internal abstract class ControlMessage { }

    internal sealed class CancelMessage : ControlMessage
    {
        internal CancelMessage(RequestId request)
        {
            Request = request;
        }

        internal RequestId Request { get; }
    }

    internal sealed class FenceMessage : ControlMessage
    {
        internal FenceMessage(SideEffectPermitToken permit)
        {
            Permit = permit;
        }

        internal SideEffectPermitToken Permit { get; }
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

        internal RegistrationMessage(Operation kind, NodeRegistration? registration, NodeRef node, ImmutableArray<NodeAttribute>? updates, CapabilityRef capability, bool available, IRegistrationObserver? observer)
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

        internal NodeRef Node { get; }

        internal ImmutableArray<NodeAttribute>? Updates { get; }

        internal CapabilityRef Capability { get; }

        internal bool Available { get; }

        internal IRegistrationObserver? Observer { get; }
    }

    internal sealed class ArmWaitMessage : ControlMessage
    {
        internal ArmWaitMessage(OperationId operation, RecordedPredicateRef predicate, PredicateDefinition definition, Principal principal, long timeoutAtLogicalTime, IWaitObserver observer)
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

        internal RecordedPredicateRef Predicate { get; }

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
        internal GateMessage(SecurityDomainId holder, bool acquire)
        {
            Holder = holder;
            Acquire = acquire;
        }

        internal SecurityDomainId Holder { get; }

        internal bool Acquire { get; }
    }

    internal sealed class TeardownMessage : ControlMessage { }

    internal sealed class SnapshotRequestMessage : ControlMessage
    {
        internal SnapshotRequestMessage(OperationId operation, ViewContractRef view, Principal principal, string scope, ISnapshotObserver observer)
        {
            Operation = operation;
            View = view;
            Principal = principal;
            Scope = scope;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal ViewContractRef View { get; }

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
        internal OpenRecordingMessage(OperationId operation, RecordingOpenRequest request, IRecordingObserver observer)
        {
            Operation = operation;
            Request = request;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal RecordingOpenRequest Request { get; }

        internal IRecordingObserver Observer { get; }
    }

    internal sealed class CloseRecordingMessage : ControlMessage
    {
        internal CloseRecordingMessage(OperationId operation, IRecordingObserver observer)
        {
            Operation = operation;
            Observer = observer;
        }

        internal OperationId Operation { get; }

        internal IRecordingObserver Observer { get; }
    }

    internal sealed class SubmissionMessage
    {
        internal SubmissionMessage(IntentSubmission submission, bool humanPriority)
        {
            Submission = submission;
            HumanPriority = humanPriority;
        }

        internal IntentSubmission Submission { get; }

        internal bool HumanPriority { get; }

        internal bool CancelRequested { get; set; }
    }
}
