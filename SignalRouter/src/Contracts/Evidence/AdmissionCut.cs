using System;

namespace SignalRouter.Contracts
{
    public sealed class AdmissionCut : EvidenceCut
    {
        public AdmissionCut(
            EvidenceSequence sequence,
            RequestId requestId,
            LogicalOrder logicalOrder,
            SemanticFingerprint fingerprint,
            CapabilityInvocation invocation,
            RecordedArguments arguments,
            ResolvedTarget resolvedTarget,
            IdentityEnvelope envelope
        )
            : base(sequence)
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException(
                    "E2 requires a non-default RequestId.",
                    nameof(requestId)
                );
            }

            if (fingerprint.IsDefault)
            {
                throw new ArgumentException(
                    "E2 requires a non-default fingerprint.",
                    nameof(fingerprint)
                );
            }

            if (resolvedTarget.IsDefault)
            {
                throw new ArgumentException(
                    "E2 requires a non-default resolved target.",
                    nameof(resolvedTarget)
                );
            }

            if (invocation == null)
            {
                throw new ArgumentNullException(nameof(invocation));
            }

            if (arguments == null)
            {
                throw new ArgumentNullException(nameof(arguments));
            }

            // 記録された形と、呼び出しの秘匿されたダイジェストは、同じアイデンティティです。
            // カットの両半分が食い違うと、リプレイできなくなってしまいます。
            if (!InvocationCanonicalizer.DigestOf(arguments).Equals(invocation.Arguments))
            {
                throw new ArgumentException(
                    "The recorded arguments do not re-digest to the invocation's argument digest.",
                    nameof(arguments)
                );
            }

            RequestId = requestId;
            LogicalOrder = logicalOrder;
            Fingerprint = fingerprint;
            Invocation = invocation;
            Arguments = arguments;
            ResolvedTarget = resolvedTarget;
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.AdmissionCut;

        public RequestId RequestId { get; }

        public LogicalOrder LogicalOrder { get; }

        public SemanticFingerprint Fingerprint { get; }

        public CapabilityInvocation Invocation { get; }

        public RecordedArguments Arguments { get; }

        public ResolvedTarget ResolvedTarget { get; }

        public IdentityEnvelope Envelope { get; }
    }
}
