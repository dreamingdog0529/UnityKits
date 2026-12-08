using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.AssetLoading.Tests.EditMode.R3
{
    public sealed class AssetLoadingR3EditModeTests
    {
        private sealed class DummyUnityAsset : ScriptableObject { }

        private sealed class FakeUnityBackend : IAssetBackend
        {
            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (typeof(T) == typeof(DummyUnityAsset))
                {
                    var asset = ScriptableObject.CreateInstance<DummyUnityAsset>();
                    asset.name = address;
                    return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>((T)(object)asset, () =>
                        {
                            if (asset != null)
                            {
                                UnityEngine.Object.DestroyImmediate(asset);
                            }
                        }));
                }

                return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>(Activator.CreateInstance<T>()));
            }
        }

        [Test]
        public async Task R3Adapter_ObservesLoadedCountInUnity()
        {
            var backend = new FakeUnityBackend();
            using var loader = new AssetLoader(backend);
            var counts = new List<int>();

            using var sub = loader.ObserveLoadedCount().Subscribe(counts.Add);
            using (var lease = await loader.LoadAsync<DummyUnityAsset>("ui"))
            {
                Assert.That(lease.IsValid, Is.True);
            }

            Assert.That(counts, Is.EqualTo(new[] { 0, 1, 0 }));
        }

        [Test]
        public async Task R3Adapter_TakeOne_DisposesSynchronously()
        {
            var backend = new FakeUnityBackend();
            using var loader = new AssetLoader(backend);
            var counts = new List<int>();

            using var sub = loader.ObserveLoadedCount().Take(1).Subscribe(counts.Add);
            using var lease = await loader.LoadAsync<DummyUnityAsset>("ui");

            Assert.That(counts, Is.EqualTo(new[] { 0 }));
        }
    }
}
