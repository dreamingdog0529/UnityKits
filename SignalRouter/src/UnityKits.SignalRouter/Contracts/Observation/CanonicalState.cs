using System;

namespace UnityKits.SignalRouter
{
    public sealed class CanonicalStateResult
    {
        private readonly byte[] _payload;

        public CanonicalStateResult(Digest contentDigest, byte[] canonicalPayload)
        {
            if (contentDigest.IsDefault)
            {
                throw new ArgumentException("A canonical-state result requires a non-default content digest.", nameof(contentDigest));
            }

            if (canonicalPayload == null)
            {
                throw new ArgumentNullException(nameof(canonicalPayload));
            }

            if (canonicalPayload.Length == 0)
            {
                throw new ArgumentException("A canonical payload is never empty.", nameof(canonicalPayload));
            }

            ContentDigest = contentDigest;
            _payload = new byte[canonicalPayload.Length];
            Array.Copy(canonicalPayload, _payload, canonicalPayload.Length);
        }

        public Digest ContentDigest { get; }

        public int Length => _payload.Length;

        public byte[] CopyPayload()
        {
            var copy = new byte[_payload.Length];
            Array.Copy(_payload, copy, _payload.Length);
            return copy;
        }
    }

    public interface IDeterministicStateCodec
    {
        CanonicalStateResult Encode(ObservationSnapshot snapshot);
    }
}
