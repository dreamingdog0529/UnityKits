using System;

namespace SignalRouter.Contracts
{
    public sealed class CanonicalStateResult
    {
        private readonly byte[] _payload;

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
            _payload = new byte[canonicalPayload.Length];
            Array.Copy(canonicalPayload, _payload, canonicalPayload.Length);
        }

        public ContentId Id { get; }

        public int Length => _payload.Length;

        public byte[] CopyPayload()
        {
            var copy = new byte[_payload.Length];
            Array.Copy(_payload, copy, _payload.Length);
            return copy;
        }
    }

    public interface ICanonicalStateCodec
    {
        CanonicalStateResult Encode(ObservationMaterialization materialization);
    }
}
