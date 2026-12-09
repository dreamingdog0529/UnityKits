using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.AssetLoading.VContainer;
using VContainer;

namespace UnityKits.AssetLoading.Tests.EditMode.VContainer
{
    public sealed class AssetLoadingVContainerEditModeTests
    {
        private sealed class DummyUnityAsset : ScriptableObject { }

        private sealed class FakeUnityBackend : IAssetBackend
        {
            public int ReleaseCount { get; private set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (typeof(T) == typeof(DummyUnityAsset))
                {
                    var asset = ScriptableObject.CreateInstance<DummyUnityAsset>();
                    asset.name = address;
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
        public async Task RegisterAssetLoading_WithBackendAndWithAddressables_Works()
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
        public async Task RegisterAssetLoading_WithBackendType_AndFactory_AndFallback_Works()
        {
            var typedBuilder = new ContainerBuilder();
            typedBuilder.RegisterAssetLoading().WithBackend<FakeUnityBackend>();
            using (var resolver = typedBuilder.Build())
            {
                var loader = resolver.Resolve<IAssetLoader>();
                using var lease = await loader.LoadAsync<DummyUnityAsset>("typed");
                Assert.That(lease.IsValid, Is.True);
            }

            var factoryBackend = new FakeUnityBackend();
            var factoryBuilder = new ContainerBuilder();
            factoryBuilder.RegisterAssetLoading().WithBackend(_ => factoryBackend);
            using (var resolver = factoryBuilder.Build())
            {
                var loader = resolver.Resolve<IAssetLoader>();
                using var lease = await loader.LoadAsync<DummyUnityAsset>("factory");
                Assert.That(lease.IsValid, Is.True);
            }

            Assert.That(factoryBackend.ReleaseCount, Is.EqualTo(1));

            var fallbackBackend = new FakeUnityBackend();
            var fallbackBuilder = new ContainerBuilder();
            fallbackBuilder.RegisterInstance<IAssetBackend>(fallbackBackend);
            fallbackBuilder.RegisterAssetLoading();
            using (var resolver = fallbackBuilder.Build())
            {
                var loader = resolver.Resolve<IAssetLoader>();
                using var lease = await loader.LoadAsync<DummyUnityAsset>("fallback");
                Assert.That(lease.IsValid, Is.True);
            }

            Assert.That(fallbackBackend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public async Task RegisterAssetLoading_ScopedResolvesAcrossMultipleScopes()
        {
            var backend = new FakeUnityBackend();
            var configuredCount = 0;
            var builder = new ContainerBuilder();
            builder.RegisterAssetLoading(Lifetime.Scoped).WithBackend(backend).Configure(_ => configuredCount++);

            using var root = builder.Build();
            using (var scope1 = root.CreateScope())
            {
                var loader1 = scope1.Resolve<IAssetLoader>();
                var lease = await loader1.LoadAsync<DummyUnityAsset>("s1");
                Assert.That(lease.IsValid, Is.True);
            }

            using (var scope2 = root.CreateScope())
            {
                var loader2 = scope2.Resolve<IAssetLoader>();
                var lease = await loader2.LoadAsync<DummyUnityAsset>("s2");
                Assert.That(lease.IsValid, Is.True);
            }

            Assert.That(configuredCount, Is.EqualTo(2));
            Assert.That(backend.ReleaseCount, Is.EqualTo(2));
        }

        [Test]
        public void RegisterAssetLoading_ConfigureThrows_DisposesCreatedLoader()
        {
            var backend = new FakeUnityBackend();
            AssetLoader? captured = null;
            var builder = new ContainerBuilder();
            builder
                .RegisterAssetLoading()
                .WithBackend(backend)
                .Configure(loader =>
                {
                    captured = loader;
                    throw new InvalidOperationException("configure-boom");
                });

            using var resolver = builder.Build();
            Assert.Throws<InvalidOperationException>(() => resolver.Resolve<IAssetLoader>());
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.IsDisposed, Is.True);
        }

        [Test]
        public void RegisterAssetLoading_NullArgumentsAndNullFactoryResult_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => ((IContainerBuilder)null!).RegisterAssetLoading());

            var builder = new ContainerBuilder();
            var reg = builder.RegisterAssetLoading();
            Assert.Throws<ArgumentNullException>(() => reg.WithBackend((IAssetBackend)null!));
            Assert.Throws<ArgumentNullException>(() => reg.WithBackend((Func<IObjectResolver, IAssetBackend>)null!));
            Assert.Throws<ArgumentNullException>(() => reg.Configure(null!));

            reg.WithBackend(_ => null!);
            using var resolver = builder.Build();
            Assert.Throws<InvalidOperationException>(() => resolver.Resolve<IAssetLoader>());
        }
    }
}
