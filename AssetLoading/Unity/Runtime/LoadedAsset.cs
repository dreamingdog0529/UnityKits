using System;

namespace UnityKits.AssetLoading
{
    public readonly struct LoadedAsset<T>
        where T : UnityEngine.Object
    {
        private readonly Action? _release;

        public LoadedAsset(T asset, Action? release = null)
        {
            if (asset is null)
                throw new ArgumentNullException(nameof(asset));

            Asset = asset;
            _release = release;
        }

        public T Asset { get; }

        internal void Release()
        {
            _release?.Invoke();
        }
    }
}
