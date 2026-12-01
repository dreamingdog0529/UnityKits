using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public enum EvidenceReadiness
    {
        Ready,

        Pending,

        Fault,
    }

    public sealed class AdmissionEvidence
    {
        public AdmissionEvidence(
            RequestId request,
            LogicalOrder order,
            SemanticFingerprint fingerprint,
            CapabilityInvocation invocation,
            RecordedArguments arguments,
            ResolvedTarget resolvedTarget,
            IdentityEnvelope envelope
        )
        {
            Request = request;
            Order = order;
            Fingerprint = fingerprint;
            Invocation = invocation ?? throw new ArgumentNullException(nameof(invocation));
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            ResolvedTarget = resolvedTarget;
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
        }

        public RequestId Request { get; }

        public LogicalOrder Order { get; }

        public SemanticFingerprint Fingerprint { get; }

        public CapabilityInvocation Invocation { get; }

        public RecordedArguments Arguments { get; }

        public ResolvedTarget ResolvedTarget { get; }

        public IdentityEnvelope Envelope { get; }
    }

    public sealed class PermitEvidence
    {
        public PermitEvidence(RequestId request, LogicalOrder order, SourceRevision watermark)
        {
            Request = request;
            Order = order;
            Watermark = watermark;
        }

        public RequestId Request { get; }

        public LogicalOrder Order { get; }

        public SourceRevision Watermark { get; }
    }

    public sealed class TerminalEvidence
    {
        public TerminalEvidence(
            RequestId request,
            LogicalOrder order,
            InteractionOutcome outcome,
            bool effectPermitted,
            bool effectStarted,
            RejectionReason? rejectionReason,
            FaultCode? faultCode,
            CancellationEvidence? cancellation,
            PostconditionResult? postcondition,
            CompletionEvidence? completion,
            SourceRevision afterWatermark,
            ValueArray<ContinuationRequest> continuations,
            ValueArray<ContinuationCommitment> commitments
        )
        {
            if (continuations.Count != commitments.Count)
            {
                throw new ArgumentException(
                    "Commitments and continuations are all-or-nothing and must agree.",
                    nameof(commitments)
                );
            }

            Request = request;
            Order = order;
            Outcome = outcome;
            EffectPermitted = effectPermitted;
            EffectStarted = effectStarted;
            RejectionReason = rejectionReason;
            FaultCode = faultCode;
            Cancellation = cancellation;
            Postcondition = postcondition;
            Completion = completion;
            AfterWatermark = afterWatermark;
            Continuations = continuations;
            Commitments = commitments;
        }

        public RequestId Request { get; }

        public LogicalOrder Order { get; }

        public InteractionOutcome Outcome { get; }

        public bool EffectPermitted { get; }

        public bool EffectStarted { get; }

        public RejectionReason? RejectionReason { get; }

        public FaultCode? FaultCode { get; }

        public CancellationEvidence? Cancellation { get; }

        public PostconditionResult? Postcondition { get; }

        public CompletionEvidence? Completion { get; }

        public SourceRevision AfterWatermark { get; }

        public ValueArray<ContinuationRequest> Continuations { get; }

        public ValueArray<ContinuationCommitment> Commitments { get; }
    }

    public interface IEvidenceCoordinator
    {
        EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence);

        EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence);

        EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence);
    }

    public sealed class NoOpEvidenceCoordinator : IEvidenceCoordinator
    {
        public static NoOpEvidenceCoordinator Instance { get; } = new NoOpEvidenceCoordinator();

        private NoOpEvidenceCoordinator() { }

        public EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence) =>
            EvidenceReadiness.Ready;

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence) =>
            EvidenceReadiness.Ready;

        public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence) =>
            EvidenceReadiness.Ready;
    }
}
