using System;
using System.Collections.Generic;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// <see cref="AssetLoader"/> を Fluent に構築するビルダー。
    /// </summary>
    public sealed class AssetLoaderBuilder
    {
        private readonly IAssetBackend _backend;
        private Func<object, bool>? _isNullAsset;
        private List<Action<AssetLoaderStats>>? _statsHandlers;
        private List<Action<AssetLoadEvent>>? _loadedHandlers;
        private List<Action<AssetReleaseEvent>>? _releasedHandlers;
        private List<Action<AssetLoadFailureEvent>>? _failedHandlers;

        internal AssetLoaderBuilder(IAssetBackend backend)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        }

        /// <summary>
        /// 破棄済みオブジェクト等を null 相当として拒否する追加判定を設定する。
        /// </summary>
        public AssetLoaderBuilder WithNullAssetPredicate(Func<object, bool>? predicate)
        {
            _isNullAsset = predicate;
            return this;
        }

        public AssetLoaderBuilder OnStatsChanged(Action<AssetLoaderStats> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_statsHandlers ??= new List<Action<AssetLoaderStats>>()).Add(handler);
            return this;
        }

        public AssetLoaderBuilder OnAssetLoaded(Action<AssetLoadEvent> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_loadedHandlers ??= new List<Action<AssetLoadEvent>>()).Add(handler);
            return this;
        }

        public AssetLoaderBuilder OnAssetReleased(Action<AssetReleaseEvent> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_releasedHandlers ??= new List<Action<AssetReleaseEvent>>()).Add(handler);
            return this;
        }

        public AssetLoaderBuilder OnLoadFailed(Action<AssetLoadFailureEvent> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_failedHandlers ??= new List<Action<AssetLoadFailureEvent>>()).Add(handler);
            return this;
        }

        public AssetLoader Build()
        {
            var loader = new AssetLoader(_backend, _isNullAsset);

            if (_statsHandlers is not null)
            {
                for (var i = 0; i < _statsHandlers.Count; i++)
                {
                    loader.StatsChanged += _statsHandlers[i];
                }
            }

            if (_loadedHandlers is not null)
            {
                for (var i = 0; i < _loadedHandlers.Count; i++)
                {
                    loader.AssetLoaded += _loadedHandlers[i];
                }
            }

            if (_releasedHandlers is not null)
            {
                for (var i = 0; i < _releasedHandlers.Count; i++)
                {
                    loader.AssetReleased += _releasedHandlers[i];
                }
            }

            if (_failedHandlers is not null)
            {
                for (var i = 0; i < _failedHandlers.Count; i++)
                {
                    loader.LoadFailed += _failedHandlers[i];
                }
            }

            return loader;
        }
    }
}
