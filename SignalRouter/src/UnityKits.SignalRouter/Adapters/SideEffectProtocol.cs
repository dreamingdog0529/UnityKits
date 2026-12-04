using System;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Adapters
{
    public sealed class SideEffectRequest
    {
        public SideEffectRequest(OperationId operationId, CapabilityInvocation invocation, InvocationPayload payload, NodeId target, string profile, string profileVersion = ContractGrammar.DefaultVersion)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Effect request requires a non-default OperationId.", nameof(operationId));
            }

            if (target.IsDefault)
            {
                throw new ArgumentException("Effect request requires a non-default target.", nameof(target));
            }

            OperationId = operationId;
            Invocation = invocation ?? throw new ArgumentNullException(nameof(invocation));
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Target = target;
            Profile = ContractGrammar.ValidateIdentifier(profile, nameof(profile));
            ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion));
        }

        public OperationId OperationId { get; }

        public CapabilityInvocation Invocation { get; }

        public InvocationPayload Payload { get; }

        public NodeId Target { get; }

        public string Profile { get; }

        public string ProfileVersion { get; }
    }

    public enum SideEffectResolutionKind
    {
        Accepted,
        Rejected,
        Succeeded,
        Faulted,
        Cancelled,
    }

    public sealed class SideEffectResolution
    {
        private static readonly SideEffectResolution _accepted = new SideEffectResolution(SideEffectResolutionKind.Accepted, null, default, default, null);

        private readonly CompletionEvidence? _evidence;
        private readonly OutcomeReason _faultCode;
        private readonly CancellationPhase _cancellationPhase;
        private readonly string? _cancellationDisposition;

        private SideEffectResolution(SideEffectResolutionKind kind, CompletionEvidence? evidence, OutcomeReason faultCode, CancellationPhase cancellationPhase, string? cancellationDisposition)
        {
            Kind = kind;
            _evidence = evidence;
            _faultCode = faultCode;
            _cancellationPhase = cancellationPhase;
            _cancellationDisposition = cancellationDisposition;
        }

        public static SideEffectResolution Accepted() => _accepted;

        public static SideEffectResolution Rejected(OutcomeReason code)
        {
            if (code.IsDefault)
            {
                throw new ArgumentException("A rejection requires a stable fault code.", nameof(code));
            }

            return new SideEffectResolution(SideEffectResolutionKind.Rejected, null, code, default, null);
        }

        public static SideEffectResolution Succeeded(CompletionEvidence? evidence = null) => new SideEffectResolution(SideEffectResolutionKind.Succeeded, evidence ?? CompletionEvidence.DefaultApplied, default, default, null);

        public static SideEffectResolution Faulted(OutcomeReason code)
        {
            if (code.IsDefault)
            {
                throw new ArgumentException("A fault requires a stable code.", nameof(code));
            }

            return new SideEffectResolution(SideEffectResolutionKind.Faulted, null, code, default, null);
        }

        public static SideEffectResolution Cancelled(CancellationPhase phase, string disposition)
        {
            if (phase == CancellationPhase.BeforeEffect)
            {
                throw new ArgumentException("An accepted effect cannot cancel BeforeEffect; pre-dispatch cancellation never reaches the executor.", nameof(phase));
            }

            return new SideEffectResolution(SideEffectResolutionKind.Cancelled, null, default, phase, ContractGrammar.ValidateCode(disposition, nameof(disposition)));
        }

        public SideEffectResolutionKind Kind { get; }

        public CompletionEvidence CompletionEvidence => Kind == SideEffectResolutionKind.Succeeded ? _evidence! : throw new InvalidOperationException("Only a success carries completion evidence.");

        public OutcomeReason FaultCode => Kind == SideEffectResolutionKind.Faulted || Kind == SideEffectResolutionKind.Rejected ? _faultCode : throw new InvalidOperationException("Only a fault or rejection carries a fault code.");

        public CancellationPhase CancellationPhase => Kind == SideEffectResolutionKind.Cancelled ? _cancellationPhase : throw new InvalidOperationException("Only a cancellation carries a phase.");

        public string CancellationDisposition => Kind == SideEffectResolutionKind.Cancelled ? _cancellationDisposition! : throw new InvalidOperationException("Only a cancellation carries a disposition.");
    }

    public readonly struct SideEffectResult
    {
        private readonly SideEffectResolution? _resolution;

        private SideEffectResult(SideEffectResolution resolution)
        {
            _resolution = resolution;
        }

        public static SideEffectResult Completed(CompletionEvidence? evidence = null) => new SideEffectResult(SideEffectResolution.Succeeded(evidence ?? CompletionEvidence.DefaultApplied));

        public static SideEffectResult Observed() => new SideEffectResult(SideEffectResolution.Succeeded(new CompletionEvidence(CapabilityDescriptor.DefaultCompletionProfile, CompletionEvidenceKind.AdapterAcknowledged)));

        public static SideEffectResult Accepted() => new SideEffectResult(SideEffectResolution.Accepted());

        public static SideEffectResult Rejected(OutcomeReason code) => new SideEffectResult(SideEffectResolution.Rejected(code));

        public static SideEffectResult Failed(OutcomeReason code) => new SideEffectResult(SideEffectResolution.Faulted(code));

        public SideEffectResolution ToResolution() => _resolution ?? SideEffectResolution.Succeeded(CompletionEvidence.DefaultApplied);
    }

    public sealed class ContinuationRequest
    {
        public ContinuationRequest(CapabilityId capability, TargetReference target, InvocationPayload? payload = null)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Continuation requires a non-default capability.", nameof(capability));
            }

            if (target.IsDefault)
            {
                throw new ArgumentException("Continuation requires a non-default target.", nameof(target));
            }

            Capability = capability;
            Target = target;
            Payload = payload ?? InvocationPayload.Empty;
        }

        public CapabilityId Capability { get; }

        public TargetReference Target { get; }

        public InvocationPayload Payload { get; }
    }

    public sealed class SideEffectCompletion
    {
        public SideEffectCompletion(OperationId operationId, SideEffectResolution resolution, ImmutableArray<ContinuationRequest>? continuations = null)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Completion requires a non-default OperationId.", nameof(operationId));
            }

            if (resolution == null)
            {
                throw new ArgumentNullException(nameof(resolution));
            }

            if (resolution.Kind == SideEffectResolutionKind.Accepted || resolution.Kind == SideEffectResolutionKind.Rejected)
            {
                throw new ArgumentException("A completion requires a terminal resolution (Succeeded, Faulted, or Cancelled).", nameof(resolution));
            }

            OperationId = operationId;
            Resolution = resolution;
            Continuations = continuations ?? ImmutableArray<ContinuationRequest>.Empty;
        }

        public OperationId OperationId { get; }

        public SideEffectResolution Resolution { get; }

        public ImmutableArray<ContinuationRequest> Continuations { get; }
    }
}
