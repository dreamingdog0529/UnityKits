using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.AssetLoading.Debug;
using UnityKits.Debug.Signals;

namespace UnityKits.AssetLoading.Tests.EditMode.Debug
{
    public sealed class AssetLoadingDebugEditModeTests
    {
        private sealed class DummyUnityAsset : ScriptableObject { }

        private sealed class FakeUnityBackend : IAssetBackend
        {
            public bool ShouldFail { get; set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ShouldFail)
                {
                    throw new InvalidOperationException("debug-fail");
                }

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
        public async Task DebugAdapter_CapturesFullStatsAndEntriesAndUnregistersOnDispose()
        {
            var backend = new FakeUnityBackend();
            using var loader = new AssetLoader(backend);
            using var hub = SignalHost.Create().Build();
            var binding = loader.BindDebug(hub, " scene ");

            using (var lease1 = await loader.LoadAsync<DummyUnityAsset>("hero"))
            using (var lease2 = lease1.Retain())
            {
                backend.ShouldFail = true;
                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await loader.LoadAsync<DummyUnityAsset>("broken")
                );
                backend.ShouldFail = false;

                using var cts = new CancellationTokenSource();
                cts.Cancel();
                Assert.CatchAsync<OperationCanceledException>(async () =>
                    await loader.LoadAsync<DummyUnityAsset>("canceled", cts.Token)
                );

                var snapshot = hub.CaptureSnapshot();
                Assert.That(snapshot.Sections, Has.Count.EqualTo(1));
                Assert.That(snapshot.Sections[0].Name, Is.EqualTo("assetLoading.scene"));

                var data = snapshot.Sections[0].Data!.Value;
                Assert.That(data.GetProperty("loaderName").GetString(), Is.EqualTo("scene"));
                Assert.That(data.GetProperty("isDisposed").GetBoolean(), Is.False);
                Assert.That(data.GetProperty("loadedCount").GetInt32(), Is.EqualTo(1));
                Assert.That(data.GetProperty("pendingCount").GetInt32(), Is.EqualTo(0));
                Assert.That(data.GetProperty("totalLeaseCount").GetInt32(), Is.EqualTo(2));
                Assert.That(data.GetProperty("totalLoads").GetInt64(), Is.EqualTo(2));
                Assert.That(data.GetProperty("totalFailures").GetInt64(), Is.EqualTo(1));
                Assert.That(data.GetProperty("totalCancellations").GetInt64(), Is.EqualTo(1));
                Assert.That(data.GetProperty("entries").GetArrayLength(), Is.EqualTo(1));
                Assert.That(data.GetProperty("entries")[0].GetProperty("address").GetString(), Is.EqualTo("hero"));
                Assert.That(
                    data.GetProperty("entries")[0].GetProperty("assetType").GetString(),
                    Is.EqualTo(nameof(DummyUnityAsset))
                );
                Assert.That(data.GetProperty("entries")[0].GetProperty("leaseCount").GetInt32(), Is.EqualTo(2));
            }

            loader.Dispose();
            var disposedSnap = hub.CaptureSnapshot();
            var disposedData = disposedSnap.Sections[0].Data!.Value;
            Assert.That(disposedData.GetProperty("isDisposed").GetBoolean(), Is.True);
            Assert.That(disposedData.GetProperty("totalReleases").GetInt64(), Is.EqualTo(1));
            Assert.That(disposedData.GetProperty("entries").GetArrayLength(), Is.EqualTo(0));

            binding.Dispose();
            Assert.That(hub.CaptureSnapshot().Sections, Is.Empty);
        }

        [Test]
        public void DebugAdapter_ValidatesArgumentsAndDefaultNames()
        {
            using var hub = SignalHost.Create().Build();
            using var loader = new AssetLoader(new FakeUnityBackend());

            Assert.Throws<ArgumentNullException>(() => ((IAssetLoader)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => loader.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => loader.BindDebug(hub, "scene", "   "));

            using var defaultBinding = loader.BindDebug(hub, "   ");
            var snap = hub.CaptureSnapshot();
            Assert.That(snap.Sections[0].Name, Is.EqualTo("assetLoading"));
            Assert.That(snap.Sections[0].Data!.Value.GetProperty("loaderName").GetString(), Is.EqualTo("default"));
        }
    }
}
