using System;

namespace UnityKits.AssetLoading
{
    public sealed class AssetLease<T> : IDisposable
        where T : UnityEngine.Object
    {
        private readonly AssetLoader _owner;
        private AssetLoader.Entry? _entry;
        private T? _asset;

        internal AssetLease(AssetLoader owner, AssetLoader.Entry entry, T asset)
        {
            _owner = owner;
            _entry = entry;
            _asset = asset;
        }

        public bool IsValid => _entry is { Released: false };

        public T Asset
        {
            get
            {
                if (_entry is not { Released: false })
                    throw new ObjectDisposedException(nameof(AssetLease<T>));

                return _asset!;
            }
        }

        public void Dispose()
        {
            if (_entry is not { } entry)
                return;

            _entry = null;
            _asset = null;
            _owner.ReleaseLease(entry);
        }
    }
}
