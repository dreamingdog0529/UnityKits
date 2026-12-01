using System;

namespace SignalRouter.Contracts
{
    public sealed class EffectPermit : EvidenceCut
    {
        public EffectPermit(
            EvidenceSequence sequence,
            RequestId requestId,
            LogicalOrder logicalOrder,
            SourceRevision watermark,
            ContentId beforeView,
            bool reusedCheckpointBlob
        )
            : base(sequence)
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException(
                    "E3 requires a non-default RequestId.",
                    nameof(requestId)
                );
            }

            if (beforeView.IsDefault)
            {
                throw new ArgumentException(
                    "E3 requires a non-default before-view ContentId.",
                    nameof(beforeView)
                );
            }

            RequestId = requestId;
            LogicalOrder = logicalOrder;
            Watermark = watermark;
            BeforeView = beforeView;
            ReusedCheckpointBlob = reusedCheckpointBlob;
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.EffectPermit;

        public RequestId RequestId { get; }

        public LogicalOrder LogicalOrder { get; }

        public SourceRevision Watermark { get; }

        public ContentId BeforeView { get; }

        public bool ReusedCheckpointBlob { get; }
    }
}
