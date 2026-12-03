using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters
{
    public readonly struct SideEffectPermitToken : IEquatable<SideEffectPermitToken>
    {
        public SideEffectPermitToken(RequestId request, RuntimeIncarnationId incarnation, ulong nonce)
        {
            if (request.IsDefault)
            {
                throw new ArgumentException("Permit requires a non-default RequestId.", nameof(request));
            }

            if (incarnation.IsDefault)
            {
                throw new ArgumentException("Permit requires a non-default incarnation.", nameof(incarnation));
            }

            Request = request;
            Incarnation = incarnation;
            Nonce = nonce;
        }

        public RequestId Request { get; }

        public RuntimeIncarnationId Incarnation { get; }

        public ulong Nonce { get; }

        public bool IsDefault => Request.IsDefault;

        public bool Equals(SideEffectPermitToken other) => Request.Equals(other.Request) && Incarnation.Equals(other.Incarnation) && Nonce == other.Nonce;

        public override bool Equals(object? obj) => obj is SideEffectPermitToken other && Equals(other);

        public override int GetHashCode()
        {
            var hash = Request.GetHashCode();
            hash = (hash * 397) ^ Incarnation.GetHashCode();
            return (hash * 397) ^ Nonce.GetHashCode();
        }

        public override string ToString() => IsDefault ? "(default)" : $"permit:{Request}#{Nonce}";

        public static bool operator ==(SideEffectPermitToken left, SideEffectPermitToken right) => left.Equals(right);

        public static bool operator !=(SideEffectPermitToken left, SideEffectPermitToken right) => !left.Equals(right);
    }

    public sealed class SideEffectRequest
    {
        public SideEffectRequest(CapabilityInvocation invocation, InvocationPayload payload, NodeRef target, SideEffectPermitToken permit, CompletionProfileRef profile)
        {
            if (target.IsDefault)
            {
                throw new ArgumentException("Effect request requires a non-default target.", nameof(target));
            }

            if (permit.IsDefault)
            {
                throw new ArgumentException("Effect request requires a non-default permit.", nameof(permit));
            }

            if (profile.IsDefault)
            {
                throw new ArgumentException("Effect request requires a non-default profile.", nameof(profile));
            }

            Invocation = invocation ?? throw new ArgumentNullException(nameof(invocation));
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Target = target;
            Permit = permit;
            Profile = profile;
        }

        public CapabilityInvocation Invocation { get; }

        public InvocationPayload Payload { get; }

        public NodeRef Target { get; }

        public SideEffectPermitToken Permit { get; }

        public CompletionProfileRef Profile { get; }
    }

    public readonly struct SideEffectAdoption : IEquatable<SideEffectAdoption>
    {
        private readonly OutcomeReason _refusal;

        private SideEffectAdoption(bool adopted, OutcomeReason refusal)
        {
            IsAdopted = adopted;
            this._refusal = refusal;
        }

        public static SideEffectAdoption Adopted => new SideEffectAdoption(true, default);

        public static SideEffectAdoption Refused(OutcomeReason code)
        {
            if (code.IsDefault)
            {
                throw new ArgumentException("A refusal requires a stable fault code.", nameof(code));
            }

            return new SideEffectAdoption(false, code);
        }

        public bool IsAdopted { get; }

        public OutcomeReason RefusalCode => !IsAdopted && !_refusal.IsDefault ? _refusal : throw new InvalidOperationException("Only a refusal carries a fault code.");

        public bool Equals(SideEffectAdoption other) => IsAdopted == other.IsAdopted && _refusal.Equals(other._refusal);

        public override bool Equals(object? obj) => obj is SideEffectAdoption other && Equals(other);

        public override int GetHashCode() => ((IsAdopted ? 1 : 0) * 397) ^ _refusal.GetHashCode();

        public override string ToString() => IsAdopted ? "Adopted" : $"Refused({_refusal})";

        public static bool operator ==(SideEffectAdoption left, SideEffectAdoption right) => left.Equals(right);

        public static bool operator !=(SideEffectAdoption left, SideEffectAdoption right) => !left.Equals(right);
    }

    public enum SideEffectResolutionKind
    {
        Succeeded,
        Faulted,
        Cancelled,
    }

    public sealed class SideEffectResolution
    {
        private readonly CompletionEvidence? _evidence;
        private readonly OutcomeReason _faultCode;
        private readonly CancellationPhase _cancellationPhase;
        private readonly string? _cancellationDisposition;

        private SideEffectResolution(SideEffectResolutionKind kind, CompletionEvidence? evidence, OutcomeReason faultCode, CancellationPhase cancellationPhase, string? cancellationDisposition)
        {
            Kind = kind;
            this._evidence = evidence;
            this._faultCode = faultCode;
            this._cancellationPhase = cancellationPhase;
            this._cancellationDisposition = cancellationDisposition;
        }

        public static SideEffectResolution Succeeded(CompletionEvidence evidence)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            return new SideEffectResolution(SideEffectResolutionKind.Succeeded, evidence, default, default, null);
        }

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
                throw new ArgumentException("An adopted effect cannot cancel BeforeEffect; pre-permit cancellation never reaches the executor.", nameof(phase));
            }

            return new SideEffectResolution(SideEffectResolutionKind.Cancelled, null, default, phase, ContractGrammar.ValidateCode(disposition, nameof(disposition)));
        }

        public SideEffectResolutionKind Kind { get; }

        public CompletionEvidence CompletionEvidence => Kind == SideEffectResolutionKind.Succeeded ? _evidence! : throw new InvalidOperationException("Only a success carries completion evidence.");

        public OutcomeReason FaultCode => Kind == SideEffectResolutionKind.Faulted ? _faultCode : throw new InvalidOperationException("Only a fault carries a fault code.");

        public CancellationPhase CancellationPhase => Kind == SideEffectResolutionKind.Cancelled ? _cancellationPhase : throw new InvalidOperationException("Only a cancellation carries a phase.");

        public string CancellationDisposition => Kind == SideEffectResolutionKind.Cancelled ? _cancellationDisposition! : throw new InvalidOperationException("Only a cancellation carries a disposition.");
    }

    public sealed class ContinuationRequest
    {
        public ContinuationRequest(CapabilityRef capability, TargetReference target, InvocationPayload payload)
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
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
        }

        public CapabilityRef Capability { get; }

        public TargetReference Target { get; }

        public InvocationPayload Payload { get; }
    }

    public sealed class SideEffectCompletion
    {
        public SideEffectCompletion(SideEffectPermitToken permit, SideEffectResolution resolution, ImmutableArray<ContinuationRequest>? continuations = null)
        {
            if (permit.IsDefault)
            {
                throw new ArgumentException("Completion requires a non-default permit.", nameof(permit));
            }

            Permit = permit;
            Resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
            Continuations = continuations ?? ImmutableArray<ContinuationRequest>.Empty;
        }

        public SideEffectPermitToken Permit { get; }

        public SideEffectResolution Resolution { get; }

        public ImmutableArray<ContinuationRequest> Continuations { get; }
    }
}
