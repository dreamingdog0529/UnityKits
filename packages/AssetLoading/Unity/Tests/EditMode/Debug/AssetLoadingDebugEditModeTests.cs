using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
            Assert.Throws<ArgumentException>(() => loader.BindDebug(hub, "scene", string.Empty));

            using var defaultBinding = loader.BindDebug(hub, "   ");
            var snap = hub.CaptureSnapshot();
            Assert.That(snap.Sections[0].Name, Is.EqualTo("assetLoading"));
            Assert.That(snap.Sections[0].Data!.Value.GetProperty("loaderName").GetString(), Is.EqualTo("default"));
        }

        [Test]
        public void DebugAdapter_TrimsCustomSectionName()
        {
            using var hub = SignalHost.Create().Build();
            using var loader = new AssetLoader(new FakeUnityBackend());

            using var binding = loader.BindDebug(hub, "scene", "  custom.assets  ");
            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Sections, Has.Count.EqualTo(1));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("custom.assets"));
            Assert.That(snapshot.Sections[0].Data!.Value.GetProperty("loaderName").GetString(), Is.EqualTo("scene"));
        }

        private sealed class SnapshotOnlyLoader : IAssetLoader
        {
            public AssetLoaderSnapshot SnapshotToReturn { get; set; }

            public AssetEntrySnapshot[] EntriesToReturn { get; set; } = Array.Empty<AssetEntrySnapshot>();

            public int CaptureSnapshotCalls { get; private set; }

            public int LoadedCount => throw new NotSupportedException();

            public int PendingCount => throw new NotSupportedException();

            public bool IsDisposed => throw new NotSupportedException();

            public event Action<AssetLoaderStats>? StatsChanged
            {
                add { }
                remove { }
            }

            public event Action<AssetLoadEvent>? AssetLoaded
            {
                add { }
                remove { }
            }

            public event Action<AssetReleaseEvent>? AssetReleased
            {
                add { }
                remove { }
            }

            public event Action<AssetLoadFailureEvent>? LoadFailed
            {
                add { }
                remove { }
            }

            public AssetLoaderStats GetStats() => throw new NotSupportedException();

            public AssetLoaderSnapshot CaptureSnapshot(List<AssetEntrySnapshot> destination)
            {
                CaptureSnapshotCalls++;
                destination.Clear();
                for (var i = 0; i < EntriesToReturn.Length; i++)
                {
                    destination.Add(EntriesToReturn[i]);
                }

                return SnapshotToReturn;
            }

            public IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries() => throw new NotSupportedException();

            public void CopyLoadedEntries(List<AssetEntrySnapshot> destination) => throw new NotSupportedException();

            public bool IsLoaded<T>(string address)
                where T : class => false;

            public bool IsPending<T>(string address)
                where T : class => false;

            public bool TryAcquireCached<T>(string address, [NotNullWhen(true)] out AssetLease<T>? lease)
                where T : class
            {
                lease = null;
                return false;
            }

            public ValueTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class => throw new NotSupportedException();

            public ValueTask<AssetLeaseGroup<T>> LoadManyAsync<T>(
                IEnumerable<string> addresses,
                CancellationToken cancellationToken = default
            )
                where T : class => throw new NotSupportedException();

            public ValueTask UseAsync<T>(
                string address,
                Action<T> action,
                CancellationToken cancellationToken = default
            )
                where T : class => throw new NotSupportedException();

            public ValueTask<TResult> UseAsync<T, TResult>(
                string address,
                Func<T, TResult> func,
                CancellationToken cancellationToken = default
            )
                where T : class => throw new NotSupportedException();

            public void Dispose() { }
        }

        [Test]
        public void DebugAdapter_CapturesConsistentSnapshotWithoutBufferCarryover()
        {
            using var hub = SignalHost.Create().Build();
            using var loader = new SnapshotOnlyLoader
            {
                SnapshotToReturn = new AssetLoaderSnapshot(
                    new AssetLoaderStats(
                        loadedCount: 2,
                        pendingCount: 1,
                        totalLeaseCount: 3,
                        totalLoads: 5,
                        cacheHits: 4,
                        dedupHits: 2,
                        totalReleases: 1,
                        totalFailures: 1,
                        totalCancellations: 1
                    ),
                    isDisposed: false
                ),
                EntriesToReturn = new[]
                {
                    new AssetEntrySnapshot(new AssetKey("a", typeof(DummyUnityAsset)), 2),
                    new AssetEntrySnapshot(new AssetKey("b", typeof(DummyUnityAsset)), 1),
                },
            };

            using var binding = loader.BindDebug(hub, "consistent");
            var callsAfterBind = loader.CaptureSnapshotCalls;
            var first = hub.CaptureSnapshot().Sections[0].Data!.Value;
            Assert.That(loader.CaptureSnapshotCalls, Is.EqualTo(callsAfterBind + 1));
            Assert.That(first.GetProperty("loaderName").GetString(), Is.EqualTo("consistent"));
            Assert.That(first.GetProperty("isDisposed").GetBoolean(), Is.False);
            Assert.That(first.GetProperty("loadedCount").GetInt32(), Is.EqualTo(2));
            Assert.That(first.GetProperty("pendingCount").GetInt32(), Is.EqualTo(1));
            Assert.That(first.GetProperty("totalLeaseCount").GetInt32(), Is.EqualTo(3));
            Assert.That(first.GetProperty("totalLoads").GetInt64(), Is.EqualTo(5));
            Assert.That(first.GetProperty("cacheHits").GetInt64(), Is.EqualTo(4));
            Assert.That(first.GetProperty("dedupHits").GetInt64(), Is.EqualTo(2));
            Assert.That(first.GetProperty("totalReleases").GetInt64(), Is.EqualTo(1));
            Assert.That(first.GetProperty("totalFailures").GetInt64(), Is.EqualTo(1));
            Assert.That(first.GetProperty("totalCancellations").GetInt64(), Is.EqualTo(1));
            Assert.That(first.GetProperty("entries").GetArrayLength(), Is.EqualTo(2));

            loader.SnapshotToReturn = new AssetLoaderSnapshot(
                new AssetLoaderStats(0, 0, 0, 5, 4, 2, 3, 1, 1),
                isDisposed: true
            );
            loader.EntriesToReturn = Array.Empty<AssetEntrySnapshot>();

            var second = hub.CaptureSnapshot().Sections[0].Data!.Value;
            Assert.That(loader.CaptureSnapshotCalls, Is.EqualTo(callsAfterBind + 2));
            Assert.That(second.GetProperty("isDisposed").GetBoolean(), Is.True);
            Assert.That(second.GetProperty("loadedCount").GetInt32(), Is.EqualTo(0));
            Assert.That(second.GetProperty("entries").GetArrayLength(), Is.EqualTo(0));
        }
    }
}
