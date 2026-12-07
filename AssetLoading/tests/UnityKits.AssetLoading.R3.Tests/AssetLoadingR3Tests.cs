using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.AssetLoading.R3.Tests
{
    public sealed class AssetLoadingR3Tests
    {
        private sealed class DummyAsset { }

        private sealed class StubBackend : IAssetBackend
        {
            public bool ShouldFail { get; set; }

            public TaskCompletionSource<bool>? Gate { get; set; }

            public async ValueTask<LoadedAsset<T>> LoadAsync<T>(
                string address,
                CancellationToken cancellationToken = default
            )
                where T : class
            {
                var gate = Gate;
                Gate = null;
                if (gate is not null)
                {
                    await gate.Task.ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (ShouldFail)
                {
                    throw new InvalidOperationException("failed");
                }

                return new LoadedAsset<T>(Activator.CreateInstance<T>());
            }
        }

        [Test]
        public async Task ObserveStats_ReplaysCurrentAndEmitsUpdates()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var history = new List<AssetLoaderStats>();

            using var sub = loader.ObserveStats(replayCurrent: true).Subscribe(history.Add);
            Assert.That(history, Has.Count.EqualTo(1));
            Assert.That(history[0].LoadedCount, Is.EqualTo(0));

            using (var lease = await loader.LoadAsync<DummyAsset>("a"))
            {
                Assert.That(history[^1].LoadedCount, Is.EqualTo(1));
                Assert.That(history[^1].TotalLeaseCount, Is.EqualTo(1));
            }

            Assert.That(history[^1].LoadedCount, Is.EqualTo(0));
            Assert.That(history[^1].TotalReleases, Is.EqualTo(1));
        }

        private static readonly int[] _zeroOne = { 0, 1 };
        private static readonly int[] _zeroOneZero = { 0, 1, 0 };

        [Test]
        public async Task ObserveLoadedCountAndPendingCount_EmitDistinctChanges()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var loadedCounts = new List<int>();
            var pendingCounts = new List<int>();

            using var subLoaded = loader.ObserveLoadedCount(replayCurrent: true).Subscribe(loadedCounts.Add);
            using var subPending = loader.ObservePendingCount(replayCurrent: true).Subscribe(pendingCounts.Add);

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.Gate = gate;

            var loadTask = loader.LoadAsync<DummyAsset>("a");
            Assert.That(pendingCounts, Is.EqualTo(_zeroOne));

            gate.TrySetResult(true);
            using (var lease1 = await loadTask)
            using (var lease2 = await loader.LoadAsync<DummyAsset>("a"))
            {
                Assert.That(loadedCounts, Is.EqualTo(_zeroOne));
                Assert.That(pendingCounts, Is.EqualTo(_zeroOneZero));
            }

            Assert.That(loadedCounts, Is.EqualTo(_zeroOneZero));
        }

        [Test]
        public async Task ObserveEvents_EmitsLoadedReleasedAndFailed()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var loaded = new List<AssetLoadEvent>();
            var released = new List<AssetReleaseEvent>();
            var failed = new List<AssetLoadFailureEvent>();

            using var sub1 = loader.ObserveAssetLoaded().Subscribe(loaded.Add);
            using var sub2 = loader.ObserveAssetReleased().Subscribe(released.Add);
            using var sub3 = loader.ObserveLoadFailed().Subscribe(failed.Add);

            using (var lease = await loader.LoadAsync<DummyAsset>("ok"))
            {
                Assert.That(loaded, Has.Count.EqualTo(1));
                Assert.That(loaded[0].Key.Address, Is.EqualTo("ok"));
            }

            Assert.That(released, Has.Count.EqualTo(1));
            Assert.That(released[0].Key.Address, Is.EqualTo("ok"));

            backend.ShouldFail = true;
            Assert.ThrowsAsync<InvalidOperationException>(async () => await loader.LoadAsync<DummyAsset>("ng"));
            Assert.That(failed, Has.Count.EqualTo(1));
            Assert.That(failed[0].Key.Address, Is.EqualTo("ng"));
        }

        [Test]
        public async Task Unsubscribe_StopsReceivingNotifications()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var count = 0;

            var sub = loader.ObserveAssetLoaded().Subscribe(_ => count++);
            sub.Dispose();

            using var lease = await loader.LoadAsync<DummyAsset>("a");
            Assert.That(count, Is.EqualTo(0));
        }
    }
}
