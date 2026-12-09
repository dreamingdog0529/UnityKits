using System;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// バックエンドが返す読み込み済みアセットと解放処理の組。
    /// </summary>
    public readonly struct LoadedAsset<T>
        where T : class
    {
        private readonly Action? _release;

        public LoadedAsset(T asset, Action? release = null)
        {
            if (asset is null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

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
