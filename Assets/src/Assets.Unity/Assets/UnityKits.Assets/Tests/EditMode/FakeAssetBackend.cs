#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Assets.Tests
{
    public sealed class TestAsset : ScriptableObject { }

    public sealed class OtherTestAsset : ScriptableObject { }

    /// <summary>
    /// Addressables の代わりに ScriptableObject を生成するフェイク。
    /// ロード回数と解放されたアセットを記録する。
    /// </summary>
    public sealed class FakeAssetBackend : IAssetBackend
    {
        private readonly Dictionary<(string Address, Type Type), int> _loadCounts = new();
        private readonly HashSet<string> _failOnLoad = new();

        /// <summary>解放されたアセットの一覧。解放の検証に使う</summary>
        public List<UnityEngine.Object> ReleasedAssets { get; } = new();

        /// <summary>次のロードが完了する前に待機するゲート。消費されると null に戻る</summary>
        public UniTaskCompletionSource? NextLoadGate { get; set; }

        public int LoadCount<T>(string address) => _loadCounts.GetValueOrDefault((address, typeof(T)));

        /// <summary>指定したアドレスのロードを失敗させる</summary>
        public FakeAssetBackend FailOnLoad(string address)
        {
            _failOnLoad.Add(address);
            return this;
        }

        public async UniTask<IAssetHandle> LoadAsync<T>(string address, CancellationToken cancellation)
            where T : UnityEngine.Object
        {
            var key = (address, typeof(T));
            _loadCounts[key] = _loadCounts.GetValueOrDefault(key) + 1;

            if (NextLoadGate is { } gate)
            {
                NextLoadGate = null;
                await gate.Task;
            }

            if (_failOnLoad.Contains(address))
            {
                throw new InvalidOperationException($"Load failed (injected): {address}");
            }

            cancellation.ThrowIfCancellationRequested();

            return new Handle(this, CreateAsset<T>(address));
        }

        private static UnityEngine.Object CreateAsset<T>(string address)
            where T : UnityEngine.Object
        {
            // AudioClip は ScriptableObject ではないため、専用の生成方法を使う
            if (typeof(T) == typeof(AudioClip))
                return AudioClip.Create(address, 44100, 1, 44100, false);

            var asset = (T)(object)ScriptableObject.CreateInstance(typeof(T));
            asset.name = address;
            return asset;
        }

        private sealed class Handle : IAssetHandle
        {
            private readonly FakeAssetBackend _owner;
            private bool _disposed;

            public Handle(FakeAssetBackend owner, UnityEngine.Object asset)
            {
                _owner = owner;
                Asset = asset;
            }

            public UnityEngine.Object Asset { get; }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;

                _owner.ReleasedAssets.Add(Asset);
                UnityEngine.Object.DestroyImmediate(Asset);
            }
        }
    }
}
