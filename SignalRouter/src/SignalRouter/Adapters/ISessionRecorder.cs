using System;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Adapters
{
    public enum EvidenceReadiness
    {
        Ready,

        Pending,

        Fault,
    }

    public sealed class AdmissionEvidence
    {
        public AdmissionEvidence(OperationId operationId, long logicalOrder, Digest semanticDigest, CapabilityInvocation invocation, RecordedArguments arguments, ResolvedTarget resolvedTarget, InvocationContext context)
        {
            OperationId = operationId;
            LogicalOrder = logicalOrder;
            SemanticDigest = semanticDigest;
            Invocation = invocation ?? throw new ArgumentNullException(nameof(invocation));
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            ResolvedTarget = resolvedTarget;
            Context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public OperationId OperationId { get; }

        public long LogicalOrder { get; }

        public Digest SemanticDigest { get; }

        public CapabilityInvocation Invocation { get; }

        public RecordedArguments Arguments { get; }

        public ResolvedTarget ResolvedTarget { get; }

        public InvocationContext Context { get; }
    }

    public sealed class DispatchEvidence
    {
        public DispatchEvidence(OperationId operationId, long logicalOrder, long watermark)
        {
            OperationId = operationId;
            LogicalOrder = logicalOrder;
            Watermark = watermark;
        }

        public OperationId OperationId { get; }

        public long LogicalOrder { get; }

        public long Watermark { get; }
    }

    public sealed class TerminalEvidence
    {
        public TerminalEvidence(OperationId operationId, long logicalOrder, InteractionOutcome outcome, bool sideEffectDispatched, bool sideEffectStarted, OutcomeReason? rejectionReason, OutcomeReason? faultCode, CancellationEvidence? cancellation, PostconditionResult? postcondition, CompletionEvidence? completion, long afterWatermark, ImmutableArray<ContinuationRequest> continuations, ImmutableArray<PendingContinuation> pendingContinuations)
        {
            if (continuations.Length != pendingContinuations.Length)
            {
                throw new ArgumentException("Pending continuations and continuation requests are all-or-nothing and must agree.", nameof(pendingContinuations));
            }

            OperationId = operationId;
            LogicalOrder = logicalOrder;
            Outcome = outcome;
            SideEffectDispatched = sideEffectDispatched;
            SideEffectStarted = sideEffectStarted;
            RejectionReason = rejectionReason;
            FaultCode = faultCode;
            Cancellation = cancellation;
            Postcondition = postcondition;
            Completion = completion;
            AfterWatermark = afterWatermark;
            Continuations = continuations;
            PendingContinuations = pendingContinuations;
        }

        public OperationId OperationId { get; }

        public long LogicalOrder { get; }

        public InteractionOutcome Outcome { get; }

        public bool SideEffectDispatched { get; }

        public bool SideEffectStarted { get; }

        public OutcomeReason? RejectionReason { get; }

        public OutcomeReason? FaultCode { get; }

        public CancellationEvidence? Cancellation { get; }

        public PostconditionResult? Postcondition { get; }

        public CompletionEvidence? Completion { get; }

        public long AfterWatermark { get; }

        public ImmutableArray<ContinuationRequest> Continuations { get; }

        public ImmutableArray<PendingContinuation> PendingContinuations { get; }
    }

    public interface ISessionRecorder
    {
        EvidenceReadiness PrepareAdmission(AdmissionEvidence evidence);

        EvidenceReadiness PrepareDispatch(DispatchEvidence evidence);

        EvidenceReadiness CommitTerminal(TerminalEvidence evidence);
    }

    public interface IRecordingSessionRecorder : ISessionRecorder
    {
        void Bind(IRecordingController recording);

        EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence);

        EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence);

        BarrierAnswer CommitExternalMutation(BarrierEvidence evidence);

        EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence);

        EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence);

        EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence);

        void NotifyTeardown();

        OutcomeReason? CloseRequested { get; }

        RecordingAdmissionPolicy AdmissionPolicy { get; }

        void OfferWaitPoll(WaitPollEvidence evidence);
    }

    public sealed class NullSessionRecorder : ISessionRecorder
    {
        public static NullSessionRecorder Instance { get; } = new NullSessionRecorder();

        private NullSessionRecorder() { }

        public EvidenceReadiness PrepareAdmission(AdmissionEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness PrepareDispatch(DispatchEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness CommitTerminal(TerminalEvidence evidence) => EvidenceReadiness.Ready;
    }
}
