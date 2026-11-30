using System;

namespace SignalRouter.Contracts
{
    public sealed class CanonicalStateResult
    {
        private readonly byte[] payload;

        public CanonicalStateResult(ContentId id, byte[] canonicalPayload)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException(
                    "A canonical-state result requires a non-default ContentId.",
                    nameof(id)
                );
            }

            if (canonicalPayload == null)
            {
                throw new ArgumentNullException(nameof(canonicalPayload));
            }

            if (canonicalPayload.Length == 0)
            {
                throw new ArgumentException(
                    "A canonical payload is never empty.",
                    nameof(canonicalPayload)
                );
            }

            Id = id;
            payload = new byte[canonicalPayload.Length];
            Array.Copy(canonicalPayload, payload, canonicalPayload.Length);
        }

        public ContentId Id { get; }

        public int Length => payload.Length;

        public byte[] CopyPayload()
        {
            var copy = new byte[payload.Length];
            Array.Copy(payload, copy, payload.Length);
            return copy;
        }
    }

    public interface ICanonicalStateCodec
    {
        CanonicalStateResult Encode(ObservationMaterialization materialization);
    }
}
