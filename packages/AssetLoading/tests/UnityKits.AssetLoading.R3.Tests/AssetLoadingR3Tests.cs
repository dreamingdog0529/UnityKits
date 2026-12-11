using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.AssetLoading.R3.Tests
{
    public sealed class AssetLoadingR3Tests
    {
        private const int SignalTimeoutMilliseconds = 5000;
        private static readonly TimeSpan _signalTimeout = TimeSpan.FromMilliseconds(SignalTimeoutMilliseconds);
        private static readonly int[] _zero = { 0 };
        private static readonly int[] _one = { 1 };
        private static readonly int[] _zeroOne = { 0, 1 };
        private static readonly int[] _zeroOneZero = { 0, 1, 0 };
        private static readonly int[] _zeroOneZeroOne = { 0, 1, 0, 1 };
        private static readonly int[] _zeroOneZeroOneZero = { 0, 1, 0, 1, 0 };
        private static readonly int[] _oneTwoThree = { 1, 2, 3 };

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

        private sealed class ControlledLoader : IAssetLoader
        {
            private Action<AssetLoaderStats>? _statsChanged;
            private Action<AssetLoadEvent>? _assetLoaded;
            private Action<AssetReleaseEvent>? _assetReleased;
            private Action<AssetLoadFailureEvent>? _loadFailed;

            public int StatsChangedSubscriberCount { get; private set; }

            public int AssetLoadedSubscriberCount { get; private set; }

            public int AssetReleasedSubscriberCount { get; private set; }

            public int LoadFailedSubscriberCount { get; private set; }

            public AssetLoaderStats CurrentStats { get; set; }

            public Func<AssetLoaderStats>? OnGetStats { get; set; }

            public int LoadedCount => CurrentStats.LoadedCount;

            public int PendingCount => CurrentStats.PendingCount;

            public bool IsDisposed { get; private set; }

            public event Action<AssetLoaderStats>? StatsChanged
            {
                add
                {
                    _statsChanged += value;
                    StatsChangedSubscriberCount++;
                }
                remove
                {
                    _statsChanged -= value;
                    StatsChangedSubscriberCount--;
                }
            }

            public event Action<AssetLoadEvent>? AssetLoaded
            {
                add
                {
                    _assetLoaded += value;
                    AssetLoadedSubscriberCount++;
                }
                remove
                {
                    _assetLoaded -= value;
                    AssetLoadedSubscriberCount--;
                }
            }

            public event Action<AssetReleaseEvent>? AssetReleased
            {
                add
                {
                    _assetReleased += value;
                    AssetReleasedSubscriberCount++;
                }
                remove
                {
                    _assetReleased -= value;
                    AssetReleasedSubscriberCount--;
                }
            }

            public event Action<AssetLoadFailureEvent>? LoadFailed
            {
                add
                {
                    _loadFailed += value;
                    LoadFailedSubscriberCount++;
                }
                remove
                {
                    _loadFailed -= value;
                    LoadFailedSubscriberCount--;
                }
            }

            public void RaiseStatsChanged(AssetLoaderStats stats)
            {
                CurrentStats = stats;
                _statsChanged?.Invoke(stats);
            }

            public void RaiseAssetLoaded(AssetLoadEvent evt) => _assetLoaded?.Invoke(evt);

            public void RaiseAssetReleased(AssetReleaseEvent evt) => _assetReleased?.Invoke(evt);

            public void RaiseLoadFailed(AssetLoadFailureEvent evt) => _loadFailed?.Invoke(evt);

            public AssetLoaderStats GetStats() => OnGetStats is not null ? OnGetStats() : CurrentStats;

            public AssetLoaderSnapshot CaptureSnapshot(List<AssetEntrySnapshot> destination)
            {
                destination.Clear();
                return new AssetLoaderSnapshot(GetStats(), IsDisposed);
            }

            public IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries() => Array.Empty<AssetEntrySnapshot>();

            public void CopyLoadedEntries(List<AssetEntrySnapshot> destination) => destination.Clear();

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

            public void Dispose() => IsDisposed = true;
        }

        private static AssetLoaderStats CreateStats(int loadedCount, int pendingCount = 0, long totalLoads = 0) =>
            new(
                loadedCount: loadedCount,
                pendingCount: pendingCount,
                totalLeaseCount: loadedCount,
                totalLoads: totalLoads,
                cacheHits: 0,
                dedupHits: 0,
                totalReleases: 0,
                totalFailures: 0,
                totalCancellations: 0
            );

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
        public async Task ObservePendingCount_DecrementsOnFailureAndCancellation()
        {
            var backend = new StubBackend();
            using var loader = new AssetLoader(backend);
            var pendingCounts = new List<int>();

            using var sub = loader.ObservePendingCount(replayCurrent: true).Subscribe(pendingCounts.Add);

            var cancelGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.Gate = cancelGate;
            using var cts = new CancellationTokenSource();

            var cancelTask = loader.LoadAsync<DummyAsset>("cancel-me", cts.Token);
            Assert.That(pendingCounts, Is.EqualTo(_zeroOne));

            cts.Cancel();
            Assert.That(cancelTask.IsCanceled, Is.True);
            Assert.That(pendingCounts, Is.EqualTo(_zeroOneZero));
            cancelGate.TrySetResult(true);

            var failGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.ShouldFail = true;
            backend.Gate = failGate;

            var failTask = loader.LoadAsync<DummyAsset>("fail-me").AsTask();
            Assert.That(pendingCounts, Is.EqualTo(_zeroOneZeroOne));

            failGate.TrySetResult(true);
            var completed = await Task.WhenAny(failTask, Task.Delay(_signalTimeout));
            Assert.That(completed, Is.SameAs(failTask));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await failTask);
            Assert.That(pendingCounts, Is.EqualTo(_zeroOneZeroOneZero));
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

        [Test]
        public void ObserveStats_EventFiredBeforeInitialSnapshot_PreservesOrderWithoutDuplicates()
        {
            using var loader = new ControlledLoader();
            var stats1 = CreateStats(loadedCount: 1, totalLoads: 1);
            var stats2 = CreateStats(loadedCount: 2, totalLoads: 2);
            loader.OnGetStats = () =>
            {
                loader.RaiseStatsChanged(stats1);
                return stats1;
            };

            var history = new List<AssetLoaderStats>();
            using var sub = loader.ObserveStats(replayCurrent: true).Subscribe(history.Add);
            Assert.That(history, Is.EqualTo(new[] { stats1 }));

            loader.RaiseStatsChanged(stats2);
            Assert.That(history, Is.EqualTo(new[] { stats1, stats2 }));
        }

        [Test]
        public void ObserveStats_MultipleEventsFiredBeforeInitialSnapshot_DoesNotInvertOrder()
        {
            using var loader = new ControlledLoader();
            var stats1 = CreateStats(loadedCount: 1, totalLoads: 1);
            var stats2 = CreateStats(loadedCount: 2, totalLoads: 2);
            loader.OnGetStats = () =>
            {
                loader.RaiseStatsChanged(stats1);
                loader.RaiseStatsChanged(stats2);
                return stats2;
            };

            var history = new List<AssetLoaderStats>();
            using var sub = loader.ObserveStats(replayCurrent: true).Subscribe(history.Add);
            Assert.That(history, Is.EqualTo(new[] { stats1, stats2 }));
        }

        [Test]
        public void ObserveLoadedCount_EventFiredBeforeInitialSnapshot_DoesNotLoseUpdate()
        {
            using var loader = new ControlledLoader();
            var stats1 = CreateStats(loadedCount: 1, totalLoads: 1);
            loader.OnGetStats = () =>
            {
                loader.RaiseStatsChanged(stats1);
                return stats1;
            };

            var replayCounts = new List<int>();
            using var replaySub = loader.ObserveLoadedCount(replayCurrent: true).Subscribe(replayCounts.Add);
            Assert.That(replayCounts, Is.EqualTo(_one));

            var noReplayCounts = new List<int>();
            using var noReplaySub = loader.ObserveLoadedCount(replayCurrent: false).Subscribe(noReplayCounts.Add);
            Assert.That(noReplayCounts, Is.EqualTo(_one));
        }

        [Test]
        public async Task ObserveStats_ConcurrentNotifications_AreSerializedInOrder()
        {
            using var loader = new ControlledLoader();
            using var enteredFirst = new ManualResetEventSlim(false);
            using var releaseFirst = new ManualResetEventSlim(false);

            var activeCalls = 0;
            var maxConcurrency = 0;
            var received = new List<int>();

            using var sub = loader
                .ObserveLoadedCount(replayCurrent: false)
                .Subscribe(count =>
                {
                    var currentActive = Interlocked.Increment(ref activeCalls);
                    if (currentActive > maxConcurrency)
                    {
                        maxConcurrency = currentActive;
                    }

                    try
                    {
                        received.Add(count);
                        if (count == 1)
                        {
                            enteredFirst.Set();
                            Assert.That(releaseFirst.Wait(_signalTimeout), Is.True);
                        }
                    }
                    finally
                    {
                        Interlocked.Decrement(ref activeCalls);
                    }
                });

            var firstTask = Task.Run(() => loader.RaiseStatsChanged(CreateStats(loadedCount: 1, totalLoads: 1)));
            Assert.That(enteredFirst.Wait(_signalTimeout), Is.True);

            var queuedTask = Task.Run(() =>
            {
                loader.RaiseStatsChanged(CreateStats(loadedCount: 2, totalLoads: 2));
                loader.RaiseStatsChanged(CreateStats(loadedCount: 3, totalLoads: 3));
            });

            var queuedDone = await Task.WhenAny(queuedTask, Task.Delay(_signalTimeout));
            Assert.That(queuedDone, Is.SameAs(queuedTask));
            await queuedTask;

            Assert.That(maxConcurrency, Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(_one));

            releaseFirst.Set();
            var firstDone = await Task.WhenAny(firstTask, Task.Delay(_signalTimeout));
            Assert.That(firstDone, Is.SameAs(firstTask));
            await firstTask;

            Assert.That(maxConcurrency, Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(_oneTwoThree));
        }

        [Test]
        public async Task ObserveStats_DisposeDuringDrain_SuppressesQueuedNotifications()
        {
            using var loader = new ControlledLoader();
            using var enteredFirst = new ManualResetEventSlim(false);
            using var releaseFirst = new ManualResetEventSlim(false);
            var received = new List<int>();

            var sub = loader
                .ObserveLoadedCount(replayCurrent: false)
                .Subscribe(count =>
                {
                    received.Add(count);
                    if (count == 1)
                    {
                        enteredFirst.Set();
                        Assert.That(releaseFirst.Wait(_signalTimeout), Is.True);
                    }
                });

            var firstTask = Task.Run(() => loader.RaiseStatsChanged(CreateStats(loadedCount: 1, totalLoads: 1)));
            Assert.That(enteredFirst.Wait(_signalTimeout), Is.True);

            var queuedTask = Task.Run(() =>
            {
                loader.RaiseStatsChanged(CreateStats(loadedCount: 2, totalLoads: 2));
                loader.RaiseStatsChanged(CreateStats(loadedCount: 3, totalLoads: 3));
            });
            var queuedDone = await Task.WhenAny(queuedTask, Task.Delay(_signalTimeout));
            Assert.That(queuedDone, Is.SameAs(queuedTask));
            await queuedTask;

            sub.Dispose();
            releaseFirst.Set();

            var firstDone = await Task.WhenAny(firstTask, Task.Delay(_signalTimeout));
            Assert.That(firstDone, Is.SameAs(firstTask));
            await firstTask;

            Assert.That(received, Is.EqualTo(_one));
            Assert.That(loader.StatsChangedSubscriberCount, Is.EqualTo(0));
        }

        [Test]
        public async Task ObserveEvents_ConcurrentNotificationsAndDispose_AreSerializedAndSuppressedAfterDispose()
        {
            await AssertEventSerializationAndDisposeAsync(
                static loader => loader.ObserveAssetLoaded(),
                static (loader, index) =>
                    loader.RaiseAssetLoaded(new AssetLoadEvent(new AssetKey($"a{index}", typeof(DummyAsset)), index)),
                static loader => loader.AssetLoadedSubscriberCount,
                static evt => evt.LeaseCount
            );

            await AssertEventSerializationAndDisposeAsync(
                static loader => loader.ObserveAssetReleased(),
                static (loader, index) =>
                    loader.RaiseAssetReleased(
                        new AssetReleaseEvent(new AssetKey($"r{index}", typeof(DummyAsset)), false)
                    ),
                static loader => loader.AssetReleasedSubscriberCount,
                static evt => int.Parse(evt.Key.Address.AsSpan(1), CultureInfo.InvariantCulture)
            );

            await AssertEventSerializationAndDisposeAsync(
                static loader => loader.ObserveLoadFailed(),
                static (loader, index) =>
                    loader.RaiseLoadFailed(
                        new AssetLoadFailureEvent(
                            new AssetKey($"f{index}", typeof(DummyAsset)),
                            new InvalidOperationException($"err{index}")
                        )
                    ),
                static loader => loader.LoadFailedSubscriberCount,
                static evt => int.Parse(evt.Key.Address.AsSpan(1), CultureInfo.InvariantCulture)
            );
        }

        private static async Task AssertEventSerializationAndDisposeAsync<TEvent>(
            Func<ControlledLoader, Observable<TEvent>> observe,
            Action<ControlledLoader, int> raise,
            Func<ControlledLoader, int> getSubscriberCount,
            Func<TEvent, int> getOrder
        )
        {
            using var loader = new ControlledLoader();
            using var enteredFirst = new ManualResetEventSlim(false);
            using var releaseFirst = new ManualResetEventSlim(false);
            var activeCalls = 0;
            var maxConcurrency = 0;
            var received = new List<int>();

            using (
                var sub = observe(loader)
                    .Subscribe(evt =>
                    {
                        var currentActive = Interlocked.Increment(ref activeCalls);
                        if (currentActive > maxConcurrency)
                        {
                            maxConcurrency = currentActive;
                        }

                        try
                        {
                            var order = getOrder(evt);
                            received.Add(order);
                            if (order == 1)
                            {
                                enteredFirst.Set();
                                Assert.That(releaseFirst.Wait(_signalTimeout), Is.True);
                            }
                        }
                        finally
                        {
                            Interlocked.Decrement(ref activeCalls);
                        }
                    })
            )
            {
                var firstTask = Task.Run(() => raise(loader, 1));
                Assert.That(enteredFirst.Wait(_signalTimeout), Is.True);

                var queuedTask = Task.Run(() =>
                {
                    raise(loader, 2);
                    raise(loader, 3);
                });
                var queuedDone = await Task.WhenAny(queuedTask, Task.Delay(_signalTimeout));
                Assert.That(queuedDone, Is.SameAs(queuedTask));
                await queuedTask;

                Assert.That(maxConcurrency, Is.EqualTo(1));
                Assert.That(received, Is.EqualTo(_one));

                releaseFirst.Set();
                var firstDone = await Task.WhenAny(firstTask, Task.Delay(_signalTimeout));
                Assert.That(firstDone, Is.SameAs(firstTask));
                await firstTask;

                Assert.That(maxConcurrency, Is.EqualTo(1));
                Assert.That(received, Is.EqualTo(_oneTwoThree));
            }

            Assert.That(getSubscriberCount(loader), Is.EqualTo(0));

            using var enteredDispose = new ManualResetEventSlim(false);
            using var releaseDispose = new ManualResetEventSlim(false);
            var receivedBeforeDispose = new List<int>();
            var sub2 = observe(loader)
                .Subscribe(evt =>
                {
                    var order = getOrder(evt);
                    receivedBeforeDispose.Add(order);
                    if (order == 1)
                    {
                        enteredDispose.Set();
                        Assert.That(releaseDispose.Wait(_signalTimeout), Is.True);
                    }
                });

            var firstDisposeTask = Task.Run(() => raise(loader, 1));
            Assert.That(enteredDispose.Wait(_signalTimeout), Is.True);

            var queuedDisposeTask = Task.Run(() =>
            {
                raise(loader, 2);
                raise(loader, 3);
            });
            var queuedDisposeDone = await Task.WhenAny(queuedDisposeTask, Task.Delay(_signalTimeout));
            Assert.That(queuedDisposeDone, Is.SameAs(queuedDisposeTask));
            await queuedDisposeTask;

            sub2.Dispose();
            releaseDispose.Set();

            var firstDisposeDone = await Task.WhenAny(firstDisposeTask, Task.Delay(_signalTimeout));
            Assert.That(firstDisposeDone, Is.SameAs(firstDisposeTask));
            await firstDisposeTask;

            Assert.That(receivedBeforeDispose, Is.EqualTo(_one));
            Assert.That(getSubscriberCount(loader), Is.EqualTo(0));
        }

        [Test]
        public void ObserveStats_OnNextThrowsDuringReplay_UnsubscribesSafely()
        {
            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => ExceptionDispatchInfo.Capture(ex).Throw());
            try
            {
                using var loader = new ControlledLoader();
                var callCount = 0;

                Assert.Throws<InvalidOperationException>(() =>
                    loader
                        .ObserveStats(replayCurrent: true)
                        .Subscribe(_ =>
                        {
                            callCount++;
                            throw new InvalidOperationException("replay-boom");
                        })
                );

                Assert.That(callCount, Is.EqualTo(1));
                Assert.That(loader.StatsChangedSubscriberCount, Is.EqualTo(0));

                loader.RaiseStatsChanged(CreateStats(loadedCount: 1, totalLoads: 1));
                Assert.That(callCount, Is.EqualTo(1));

                var countCalls = 0;
                Assert.Throws<InvalidOperationException>(() =>
                    loader
                        .ObserveLoadedCount(replayCurrent: true)
                        .Subscribe(_ =>
                        {
                            countCalls++;
                            throw new InvalidOperationException("count-replay-boom");
                        })
                );

                Assert.That(countCalls, Is.EqualTo(1));
                Assert.That(loader.StatsChangedSubscriberCount, Is.EqualTo(0));

                loader.RaiseStatsChanged(CreateStats(loadedCount: 2, totalLoads: 2));
                Assert.That(countCalls, Is.EqualTo(1));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [Test]
        public void ObserveStats_OnNextThrowsDuringNormalNotification_UnsubscribesSafely()
        {
            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => ExceptionDispatchInfo.Capture(ex).Throw());
            try
            {
                using var loader = new ControlledLoader();
                var callCount = 0;

                using var sub = loader
                    .ObserveStats(replayCurrent: false)
                    .Subscribe(_ =>
                    {
                        callCount++;
                        throw new InvalidOperationException("notify-boom");
                    });

                Assert.That(loader.StatsChangedSubscriberCount, Is.EqualTo(1));
                Assert.Throws<InvalidOperationException>(() =>
                    loader.RaiseStatsChanged(CreateStats(loadedCount: 1, totalLoads: 1))
                );

                Assert.That(callCount, Is.EqualTo(1));
                Assert.That(loader.StatsChangedSubscriberCount, Is.EqualTo(0));

                loader.RaiseStatsChanged(CreateStats(loadedCount: 2, totalLoads: 2));
                Assert.That(callCount, Is.EqualTo(1));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [Test]
        public void ObserveCount_ReplayFalse_IgnoresUnrelatedStatsChangeMatchingInitialValue()
        {
            using var loader = new ControlledLoader();
            var loadedValues = new List<int>();
            var pendingValues = new List<int>();

            using var loadedSub = loader.ObserveLoadedCount(replayCurrent: false).Subscribe(loadedValues.Add);
            using var pendingSub = loader.ObservePendingCount(replayCurrent: false).Subscribe(pendingValues.Add);

            loader.RaiseStatsChanged(CreateStats(loadedCount: 0, pendingCount: 1));
            Assert.That(loadedValues, Is.Empty);
            Assert.That(pendingValues, Is.EqualTo(_one));

            loader.RaiseStatsChanged(CreateStats(loadedCount: 1, pendingCount: 1));
            Assert.That(loadedValues, Is.EqualTo(_one));
            Assert.That(pendingValues, Is.EqualTo(_one));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ObserveLoadedCount_Subscribe_RegistersHandlerBeforeSingleInitialSnapshot(bool replayCurrent)
        {
            using var loader = new ControlledLoader();
            var getStatsCalls = 0;
            var subscribersAtSnapshot = 0;
            loader.OnGetStats = () =>
            {
                getStatsCalls++;
                subscribersAtSnapshot = loader.StatsChangedSubscriberCount;
                return CreateStats(loadedCount: 1, totalLoads: 1);
            };

            using var sub = loader.ObserveLoadedCount(replayCurrent).Subscribe(_ => { });

            Assert.That(getStatsCalls, Is.EqualTo(1));
            Assert.That(subscribersAtSnapshot, Is.EqualTo(1));
        }
    }
}
