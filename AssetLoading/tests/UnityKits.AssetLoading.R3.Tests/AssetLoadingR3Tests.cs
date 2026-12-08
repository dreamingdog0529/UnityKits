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

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                var gate = Gate;
                Gate = null;
                if (gate is not null)
                {
                    return LoadWithGateAsync<T>(gate, cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (ShouldFail)
                {
                    throw new InvalidOperationException("failed");
                }

                return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>(Activator.CreateInstance<T>()));
            }

            private async ValueTask<LoadedAsset<T>> LoadWithGateAsync<T>(
                TaskCompletionSource<bool> gate,
                CancellationToken cancellationToken
            )
                where T : class
            {
                await gate.Task.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (ShouldFail)
                {
                    throw new InvalidOperationException("failed");
                }

                return new LoadedAsset<T>(Activator.CreateInstance<T>());
            }
        }

        [Test]
        public void ObserveMethods_NullLoader_ThrowsArgumentNullException()
        {
            IAssetLoader loader = null!;
            Assert.Throws<ArgumentNullException>(() => loader.ObserveStats());
            Assert.Throws<ArgumentNullException>(() => loader.ObserveLoadedCount());
            Assert.Throws<ArgumentNullException>(() => loader.ObservePendingCount());
            Assert.Throws<ArgumentNullException>(() => loader.ObserveAssetLoaded());
            Assert.Throws<ArgumentNullException>(() => loader.ObserveAssetReleased());
            Assert.Throws<ArgumentNullException>(() => loader.ObserveLoadFailed());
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

        [Test]
        public async Task ObserveStats_ReplayFalse_DoesNotEmitInitial()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var history = new List<AssetLoaderStats>();

            using var sub = loader.ObserveStats(replayCurrent: false).Subscribe(history.Add);
            Assert.That(history, Is.Empty);

            using var lease = await loader.LoadAsync<DummyAsset>("a");
            Assert.That(history, Is.Not.Empty);
            Assert.That(history[^1].LoadedCount, Is.EqualTo(1));
        }

        private static readonly int[] _zero = { 0 };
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
        public void ObserveLoadedCount_SyncChangeDuringReplay_DoesNotDropUpdate()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var counts = new List<int>();
            AssetLease<DummyAsset>? acquired = null;

            using var sub = loader
                .ObserveLoadedCount(replayCurrent: true)
                .Subscribe(count =>
                {
                    counts.Add(count);
                    if (count == 0 && acquired is null)
                    {
                        acquired = loader.LoadAsync<DummyAsset>("sync").AsTask().GetAwaiter().GetResult();
                    }
                });

            Assert.That(counts, Is.EqualTo(_zeroOne));
            acquired?.Dispose();
            Assert.That(counts, Is.EqualTo(_zeroOneZero));
        }

        [Test]
        public async Task ObserveLoadedCount_TakeOne_DisposesImmediatelyWithoutReceivingFurtherUpdates()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var counts = new List<int>();

            using var sub = loader.ObserveLoadedCount(replayCurrent: true).Take(1).Subscribe(counts.Add);
            Assert.That(counts, Is.EqualTo(_zero));

            using var lease = await loader.LoadAsync<DummyAsset>("a");
            Assert.That(counts, Is.EqualTo(_zero));
        }

        [Test]
        public void ObservePendingCount_DecrementsOnFailureAndCancellation()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var pendingCounts = new List<int>();

            using var sub = loader.ObservePendingCount(replayCurrent: true).Subscribe(pendingCounts.Add);

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.Gate = gate;
            using var cts = new CancellationTokenSource();

            var loadTask = loader.LoadAsync<DummyAsset>("cancel-me", cts.Token);
            Assert.That(pendingCounts, Is.EqualTo(_zeroOne));

            cts.Cancel();
            Assert.That(loadTask.IsCanceled, Is.True);
            Assert.That(pendingCounts, Is.EqualTo(_zeroOneZero));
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
        public async Task Unsubscribe_StopsReceivingNotificationsAndDoubleDisposeIsIdempotent()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var count = 0;

            var sub = loader.ObserveAssetLoaded().Subscribe(_ => count++);
            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());

            using var lease = await loader.LoadAsync<DummyAsset>("a");
            Assert.That(count, Is.EqualTo(0));
        }
    }
}
