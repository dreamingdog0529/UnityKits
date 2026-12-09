using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLoadingEditModeTests
    {
        private sealed class DummyUnityAsset : ScriptableObject { }

        private sealed class FakeUnityBackend : IAssetBackend
        {
            public bool ReturnDestroyed { get; set; }

            public int LoadCount { get; private set; }

            public int ReleaseCount { get; private set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                LoadCount++;

                if (typeof(T) == typeof(DummyUnityAsset))
                {
                    var asset = ScriptableObject.CreateInstance<DummyUnityAsset>();
                    asset.name = address;
                    if (ReturnDestroyed)
                    {
                        UnityEngine.Object.DestroyImmediate(asset);
                    }

                    var released = false;
                    return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>((T)(object)asset, () =>
                        {
                            if (released)
                            {
                                return;
                            }

                            released = true;
                            ReleaseCount++;
                            if (asset != null)
                            {
                                UnityEngine.Object.DestroyImmediate(asset);
                            }
                        }));
                }

                return new ValueTask<LoadedAsset<T>>(
                    new LoadedAsset<T>(Activator.CreateInstance<T>(), () => ReleaseCount++)
                );
            }
        }

        [Test]
        public void AddressablesAssetBackend_DefaultAndParameterlessLoader_Succeed()
        {
            Assert.That(AddressablesAssetBackend.Default, Is.Not.Null);
            Assert.That(AddressablesAssetBackend.Default, Is.SameAs(AddressablesAssetBackend.Default));

            using var loader = new AssetLoader();
            Assert.That(loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void AddressablesAssetBackend_InvalidAddressOrCanceled_Throws()
        {
            var backend = AddressablesAssetBackend.Default;
            Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.LoadAsync<GameObject>(null!));
            Assert.ThrowsAsync<ArgumentException>(async () => await backend.LoadAsync<GameObject>("   "));

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await backend.LoadAsync<GameObject>("missing", cts.Token)
            );
        }

        [Test]
        public void UnityDestroyedObject_IsRejectedByDefaultAndReleased()
        {
            var backend = new FakeUnityBackend { ReturnDestroyed = true };
            using var loader = new AssetLoader(backend);

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await loader.LoadAsync<DummyUnityAsset>("destroyed")
            );
            Assert.That(backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task CachedUnityObject_DestroyedExternally_ReloadsOnNextLoad()
        {
            var backend = new FakeUnityBackend();
            using var loader = new AssetLoader(backend);

            var first = await loader.LoadAsync<DummyUnityAsset>("hero");
            UnityEngine.Object.DestroyImmediate(first.Asset);

            Assert.That(loader.TryAcquireCached<DummyUnityAsset>("hero", out var cached), Is.False);
            Assert.That(cached, Is.Null);
            Assert.That(first.IsValid, Is.False);
            Assert.That(backend.ReleaseCount, Is.EqualTo(1));

            using var reloaded = await loader.LoadAsync<DummyUnityAsset>("hero");
            Assert.That(reloaded.IsValid, Is.True);
            Assert.That(reloaded.Asset != null, Is.True);
            Assert.That(backend.LoadCount, Is.EqualTo(2));
        }
    }
}
