using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class TestAsset : ScriptableObject { }

    public sealed class OtherTestAsset : ScriptableObject { }

    public sealed class FakeAssetBackend : IAssetBackend
    {
        private const int TestAudioSampleCount = 44100;
        private const int TestAudioChannels = 1;
        private const int TestAudioFrequency = 44100;

        private readonly Dictionary<(string Address, Type Type), int> _loadCounts = new();
        private readonly HashSet<string> _failOnLoad = new(StringComparer.Ordinal);

        public List<UnityEngine.Object> ReleasedAssets { get; } = new();

        public int ReleaseInvocationCount { get; private set; }

        public CancellationToken LastCancellationToken { get; private set; }

        public UniTaskCompletionSource? NextLoadGate { get; set; }

        public bool IgnoreCancellation { get; set; }

        public bool ReturnDefaultLoadedAsset { get; set; }

        public bool ReturnDestroyedAsset { get; set; }

        public int LoadCount<T>(string address) => _loadCounts.GetValueOrDefault((address, typeof(T)));

        public FakeAssetBackend FailOnLoad(string address)
        {
            _failOnLoad.Add(address);
            return this;
        }

        public FakeAssetBackend ClearFailOnLoad(string address)
        {
            _failOnLoad.Remove(address);
            return this;
        }

        public async UniTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            LastCancellationToken = cancellationToken;

            var key = (address, typeof(T));
            _loadCounts[key] = _loadCounts.GetValueOrDefault(key) + 1;

            if (NextLoadGate is { } gate)
            {
                NextLoadGate = null;
                await gate.Task;
            }

            if (_failOnLoad.Contains(address))
                throw new InvalidOperationException($"Load failed (injected): {address}");

            if (!IgnoreCancellation)
                cancellationToken.ThrowIfCancellationRequested();

            if (ReturnDefaultLoadedAsset)
                return default;

            var asset = CreateAsset<T>(address);
            if (ReturnDestroyedAsset)
                UnityEngine.Object.DestroyImmediate(asset);

            var released = false;
            return new LoadedAsset<T>(asset, () =>
            {
                if (released)
                    return;
                released = true;

                ReleaseInvocationCount++;
                ReleasedAssets.Add(asset);
                if (asset != null)
                    UnityEngine.Object.DestroyImmediate(asset);
            });
        }

        private static T CreateAsset<T>(string address)
            where T : UnityEngine.Object
        {
            if (typeof(T) == typeof(AudioClip))
                return (T)(object)AudioClip.Create(address, TestAudioSampleCount, TestAudioChannels, TestAudioFrequency, false);

            var asset = (T)(object)ScriptableObject.CreateInstance(typeof(T));
            asset.name = address;
            return asset;
        }
    }
}
