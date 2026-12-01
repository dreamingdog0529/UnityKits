using System;
using SignalRouter.Contracts;

namespace SignalRouter.AdapterSdk
{
    public readonly struct EffectPermitToken : IEquatable<EffectPermitToken>
    {
        public EffectPermitToken(RequestId request, RuntimeIncarnationId incarnation, ulong nonce)
        {
            if (request.IsDefault)
            {
                throw new ArgumentException(
                    "Permit requires a non-default RequestId.",
                    nameof(request)
                );
            }

            if (incarnation.IsDefault)
            {
                throw new ArgumentException(
                    "Permit requires a non-default incarnation.",
                    nameof(incarnation)
                );
            }

            Request = request;
            Incarnation = incarnation;
            Nonce = nonce;
        }

        public RequestId Request { get; }

        public RuntimeIncarnationId Incarnation { get; }

        public ulong Nonce { get; }

        public bool IsDefault => Request.IsDefault;

        public bool Equals(EffectPermitToken other) =>
            Request.Equals(other.Request)
            && Incarnation.Equals(other.Incarnation)
            && Nonce == other.Nonce;

        public override bool Equals(object? obj) => obj is EffectPermitToken other && Equals(other);

        public override int GetHashCode()
        {
            var hash = Request.GetHashCode();
            hash = (hash * 397) ^ Incarnation.GetHashCode();
            return (hash * 397) ^ Nonce.GetHashCode();
        }

        public override string ToString() => IsDefault ? "(default)" : $"permit:{Request}#{Nonce}";

        public static bool operator ==(EffectPermitToken left, EffectPermitToken right) =>
            left.Equals(right);

        public static bool operator !=(EffectPermitToken left, EffectPermitToken right) =>
            !left.Equals(right);
    }

    public sealed class EffectRequest
    {
        public EffectRequest(
            CapabilityInvocation invocation,
            InvocationPayload payload,
            NodeRef target,
            EffectPermitToken permit,
            CompletionProfileRef profile
        )
        {
            if (target.IsDefault)
            {
                throw new ArgumentException(
                    "Effect request requires a non-default target.",
                    nameof(target)
                );
            }

            if (permit.IsDefault)
            {
                throw new ArgumentException(
                    "Effect request requires a non-default permit.",
                    nameof(permit)
                );
            }

            if (profile.IsDefault)
            {
                throw new ArgumentException(
                    "Effect request requires a non-default profile.",
                    nameof(profile)
                );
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

        public EffectPermitToken Permit { get; }

        public CompletionProfileRef Profile { get; }
    }

    public readonly struct EffectAdoption : IEquatable<EffectAdoption>
    {
        private readonly FaultCode _refusal;

        private EffectAdoption(bool adopted, FaultCode refusal)
        {
            IsAdopted = adopted;
            this._refusal = refusal;
        }

        public static EffectAdoption Adopted => new EffectAdoption(true, default);

        public static EffectAdoption Refused(FaultCode code)
        {
            if (code.IsDefault)
            {
                throw new ArgumentException(
                    "A refusal requires a stable fault code.",
                    nameof(code)
                );
            }

            return new EffectAdoption(false, code);
        }

        public bool IsAdopted { get; }

        public FaultCode RefusalCode =>
            !IsAdopted && !_refusal.IsDefault
                ? _refusal
                : throw new InvalidOperationException("Only a refusal carries a fault code.");

        public bool Equals(EffectAdoption other) =>
            IsAdopted == other.IsAdopted && _refusal.Equals(other._refusal);

        public override bool Equals(object? obj) => obj is EffectAdoption other && Equals(other);

        public override int GetHashCode() => ((IsAdopted ? 1 : 0) * 397) ^ _refusal.GetHashCode();

        public override string ToString() => IsAdopted ? "Adopted" : $"Refused({_refusal})";

        public static bool operator ==(EffectAdoption left, EffectAdoption right) =>
            left.Equals(right);

        public static bool operator !=(EffectAdoption left, EffectAdoption right) =>
            !left.Equals(right);
    }

    public enum EffectResolutionKind
    {
        Succeeded,
        Faulted,
        Cancelled,
    }

    public sealed class EffectResolution
    {
        private readonly CompletionEvidence? _evidence;
        private readonly FaultCode _faultCode;
        private readonly CancellationPhase _cancellationPhase;
        private readonly string? _cancellationDisposition;

        private EffectResolution(
            EffectResolutionKind kind,
            CompletionEvidence? evidence,
            FaultCode faultCode,
            CancellationPhase cancellationPhase,
            string? cancellationDisposition
        )
        {
            Kind = kind;
            this._evidence = evidence;
            this._faultCode = faultCode;
            this._cancellationPhase = cancellationPhase;
            this._cancellationDisposition = cancellationDisposition;
        }

        public static EffectResolution Succeeded(CompletionEvidence evidence)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            return new EffectResolution(
                EffectResolutionKind.Succeeded,
                evidence,
                default,
                default,
                null
            );
        }

        public static EffectResolution Faulted(FaultCode code)
        {
            if (code.IsDefault)
            {
                throw new ArgumentException("A fault requires a stable code.", nameof(code));
            }

            return new EffectResolution(EffectResolutionKind.Faulted, null, code, default, null);
        }

        public static EffectResolution Cancelled(CancellationPhase phase, string disposition)
        {
            if (phase == CancellationPhase.BeforeEffect)
            {
                throw new ArgumentException(
                    "An adopted effect cannot cancel BeforeEffect; pre-permit cancellation never reaches the executor.",
                    nameof(phase)
                );
            }

            return new EffectResolution(
                EffectResolutionKind.Cancelled,
                null,
                default,
                phase,
                ContractGrammar.ValidateCode(disposition, nameof(disposition))
            );
        }

        public EffectResolutionKind Kind { get; }

        public CompletionEvidence CompletionEvidence =>
            Kind == EffectResolutionKind.Succeeded
                ? _evidence!
                : throw new InvalidOperationException(
                    "Only a success carries completion evidence."
                );

        public FaultCode FaultCode =>
            Kind == EffectResolutionKind.Faulted
                ? _faultCode
                : throw new InvalidOperationException("Only a fault carries a fault code.");

        public CancellationPhase CancellationPhase =>
            Kind == EffectResolutionKind.Cancelled
                ? _cancellationPhase
                : throw new InvalidOperationException("Only a cancellation carries a phase.");

        public string CancellationDisposition =>
            Kind == EffectResolutionKind.Cancelled
                ? _cancellationDisposition!
                : throw new InvalidOperationException("Only a cancellation carries a disposition.");
    }

    public sealed class ContinuationRequest
    {
        public ContinuationRequest(
            CapabilityContractRef capability,
            TargetReference target,
            InvocationPayload payload
        )
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException(
                    "Continuation requires a non-default capability.",
                    nameof(capability)
                );
            }

            if (target.IsDefault)
            {
                throw new ArgumentException(
                    "Continuation requires a non-default target.",
                    nameof(target)
                );
            }

            Capability = capability;
            Target = target;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
        }

        public CapabilityContractRef Capability { get; }

        public TargetReference Target { get; }

        public InvocationPayload Payload { get; }
    }

    public sealed class EffectCompletion
    {
        public EffectCompletion(
            EffectPermitToken permit,
            EffectResolution resolution,
            ValueArray<ContinuationRequest>? continuations = null
        )
        {
            if (permit.IsDefault)
            {
                throw new ArgumentException(
                    "Completion requires a non-default permit.",
                    nameof(permit)
                );
            }

            Permit = permit;
            Resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
            Continuations = continuations ?? ValueArray<ContinuationRequest>.Empty;
        }

        public EffectPermitToken Permit { get; }

        public EffectResolution Resolution { get; }

        public ValueArray<ContinuationRequest> Continuations { get; }
    }
}
