using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityKits.AssetLoading.Addressables;
using UnityKits.AssetLoading.Debug;
using UnityKits.AssetLoading.VContainer;
using UnityKits.Debug;
using VContainer;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLoadingEditModeTests
    {
        private sealed class DummyUnityAsset : ScriptableObject { }

        private sealed class FakeUnityBackend : IAssetBackend
        {
            public bool ReturnDestroyed { get; set; }

            public int ReleaseCount { get; private set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();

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
        public void AddressablesAssetBackend_DefaultAndCreateLoader_Succeed()
        {
            Assert.That(AddressablesAssetBackend.Default, Is.Not.Null);
            Assert.That(AddressablesAssetBackend.Default, Is.SameAs(AddressablesAssetBackend.Default));

            using var loader = AddressablesAssetBackend.CreateLoader().Build();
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
        public void UnityNullPredicate_RejectsDestroyedScriptableObjectAndReleases()
        {
            var backend = new FakeUnityBackend { ReturnDestroyed = true };
            using var loader = AssetLoader
                .Create(backend)
                .WithNullAssetPredicate(AddressablesAssetBackend.IsUnityNull)
                .Build();

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await loader.LoadAsync<DummyUnityAsset>("destroyed")
            );
            Assert.That(backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task VContainer_RegisterAssetLoading_WithBackendAndWithAddressables_Works()
        {
            var backend = new FakeUnityBackend();
            var builder = new ContainerBuilder();
            builder.RegisterAssetLoading(Lifetime.Scoped).WithBackend(backend);

            using (var resolver = builder.Build())
            {
                var loader = resolver.Resolve<AssetLoader>();
                var iface = resolver.Resolve<IAssetLoader>();
                Assert.That(iface, Is.SameAs(loader));

                var lease = await loader.LoadAsync<DummyUnityAsset>("unit");
                Assert.That(lease.IsValid, Is.True);
                Assert.That(loader.LoadedCount, Is.EqualTo(1));
            }

            Assert.That(backend.ReleaseCount, Is.EqualTo(1));

            var addrBuilder = new ContainerBuilder();
            addrBuilder.RegisterAssetLoading().WithAddressables();
            using var addrResolver = addrBuilder.Build();
            Assert.That(addrResolver.Resolve<IAssetLoader>(), Is.Not.Null);
        }

        [Test]
        public async Task VContainer_RegisterAssetLoading_WithBackendType_ResolvesBackend()
        {
            var builder = new ContainerBuilder();
            builder.RegisterAssetLoading().WithBackend<FakeUnityBackend>();

            using var resolver = builder.Build();
            var loader = resolver.Resolve<IAssetLoader>();
            using var lease = await loader.LoadAsync<DummyUnityAsset>("typed");
            Assert.That(lease.IsValid, Is.True);
        }

        [Test]
        public async Task DebugAdapter_CapturesLoadedEntriesAndStats()
        {
            var backend = new FakeUnityBackend();
            using var loader = new AssetLoader(backend);
            var hub = new DebugHub();
            using var binding = loader.BindDebug(hub, "scene");

            using var lease1 = await loader.LoadAsync<DummyUnityAsset>("hero");
            using var lease2 = lease1.Retain();

            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Sections, Has.Count.EqualTo(1));
            var data = snapshot.Sections[0].Data!.Value;
            Assert.That(data.GetProperty("loaderName").GetString(), Is.EqualTo("scene"));
            Assert.That(data.GetProperty("loadedCount").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("totalLeaseCount").GetInt32(), Is.EqualTo(2));
            Assert.That(data.GetProperty("entries").GetArrayLength(), Is.EqualTo(1));
            Assert.That(data.GetProperty("entries")[0].GetProperty("address").GetString(), Is.EqualTo("hero"));
            Assert.That(data.GetProperty("entries")[0].GetProperty("leaseCount").GetInt32(), Is.EqualTo(2));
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
    }
}
