using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLoaderTests : IDisposable
    {
        private FakeAssetBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new FakeAssetBackend();
            _loader = new AssetLoader(_backend, static obj => obj is TestAsset { IsDestroyed: true });
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        public void Dispose()
        {
            _loader?.Dispose();
        }

        [Test]
        public void Constructor_NullBackend_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new AssetLoader(null!));
        }

        [Test]
        public void LoadedAsset_NullAsset_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new LoadedAsset<TestAsset>(null!));
        }

        [Test]
        public void LoadedAsset_Release_InvokesDelegateAndHandlesNullRelease()
        {
            var asset = new TestAsset("a");
            var releaseCount = 0;
            var loaded = new LoadedAsset<TestAsset>(asset, () => releaseCount++);
            Assert.That(loaded.Asset, Is.SameAs(asset));

            loaded.Release();
            Assert.That(releaseCount, Is.EqualTo(1));

            var noRelease = new LoadedAsset<TestAsset>(asset);
            Assert.DoesNotThrow(() => noRelease.Release());
        }

        [Test]
        public void AssetKey_EqualityUsesOrdinalAddressAndType()
        {
            var a1 = new AssetKey("hero", typeof(TestAsset));
            var a2 = new AssetKey("hero", typeof(TestAsset));
            var upper = new AssetKey("HERO", typeof(TestAsset));
            var otherType = new AssetKey("hero", typeof(OtherTestAsset));

            Assert.That(a1 == a2, Is.True);
            Assert.That(a1 != upper, Is.True);
            Assert.That(a1 != otherType, Is.True);
            Assert.That(a1.Equals((object)a2), Is.True);
            Assert.That(a1.Equals("hero"), Is.False);
            Assert.That(a1.GetHashCode(), Is.EqualTo(a2.GetHashCode()));
            Assert.That(a1.ToString(), Is.EqualTo("hero (TestAsset)"));
        }

        [Test]
        public void AssetKey_InvalidArgumentsAndDefault_BehaveSafely()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new AssetKey(null!, typeof(TestAsset)));
            Assert.Throws<ArgumentException>(() => _ = new AssetKey("   ", typeof(TestAsset)));
            Assert.Throws<ArgumentNullException>(() => _ = new AssetKey("hero", null!));

            AssetKey def = default;
            Assert.DoesNotThrow(() => _ = def.GetHashCode());
            Assert.That(def.Equals(default), Is.True);
            Assert.That(def.ToString(), Is.EqualTo(" (null)"));
        }

        [Test]
        public void EventStructs_ValueEqualityAndNullValidation_Work()
        {
            var key = new AssetKey("hero", typeof(TestAsset));
            var otherKey = new AssetKey("enemy", typeof(TestAsset));

            var s1 = new AssetLoaderStats(1, 2, 3, 4, 5, 6, 7, 8, 9);
            var s2 = new AssetLoaderStats(1, 2, 3, 4, 5, 6, 7, 8, 9);
            var s3 = new AssetLoaderStats(0, 2, 3, 4, 5, 6, 7, 8, 9);
            Assert.That(s1 == s2, Is.True);
            Assert.That(s1 != s3, Is.True);
            Assert.That(s1.Equals((object)s2), Is.True);
            Assert.That(s1.GetHashCode(), Is.EqualTo(s2.GetHashCode()));

            var snap1 = new AssetEntrySnapshot(key, 2);
            var snap2 = new AssetEntrySnapshot(key, 2);
            var snap3 = new AssetEntrySnapshot(otherKey, 2);
            Assert.That(snap1 == snap2, Is.True);
            Assert.That(snap1 != snap3, Is.True);
            Assert.That(snap1.GetHashCode(), Is.EqualTo(snap2.GetHashCode()));

            var load1 = new AssetLoadEvent(key, 1);
            var load2 = new AssetLoadEvent(key, 1);
            Assert.That(load1 == load2, Is.True);
            Assert.That(load1.GetHashCode(), Is.EqualTo(load2.GetHashCode()));

            var rel1 = new AssetReleaseEvent(key, true);
            var rel2 = new AssetReleaseEvent(key, true);
            var rel3 = new AssetReleaseEvent(key, false);
            Assert.That(rel1 == rel2, Is.True);
            Assert.That(rel1 != rel3, Is.True);
            Assert.That(rel1.GetHashCode(), Is.EqualTo(rel2.GetHashCode()));

            var ex = new InvalidOperationException("err");
            var fail1 = new AssetLoadFailureEvent(key, ex);
            var fail2 = new AssetLoadFailureEvent(key, ex);
            var fail3 = new AssetLoadFailureEvent(key, new InvalidOperationException("err"));
            Assert.That(fail1 == fail2, Is.True);
            Assert.That(fail1 != fail3, Is.True);
            Assert.That(fail1.GetHashCode(), Is.EqualTo(fail2.GetHashCode()));
            Assert.Throws<ArgumentNullException>(() => _ = new AssetLoadFailureEvent(key, null!));
        }

        [Test]
        public async Task LoadAsync_ReturnsLeaseAndDisposeReleasesAsset()
        {
            var lease = await _loader.LoadAsync<TestAsset>("a");
            var asset = lease.Asset;

            Assert.That(asset, Is.Not.Null);
            Assert.That(lease.Address, Is.EqualTo("a"));
            Assert.That(lease.IsValid, Is.True);
            Assert.That(lease.TryGetAsset(out var got), Is.True);
            Assert.That(got, Is.SameAs(asset));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_loader.IsLoaded<TestAsset>("a"), Is.True);

            lease.Dispose();

            Assert.That(lease.IsValid, Is.False);
            Assert.That(lease.TryGetAsset(out var afterDispose), Is.False);
            Assert.That(afterDispose, Is.Null);
            Assert.Throws<ObjectDisposedException>(() => _ = lease.Asset);
            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new object[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.IsLoaded<TestAsset>("a"), Is.False);
        }

        [Test]
        public async Task Lease_DoubleDispose_IsIdempotentAndDoesNotDecrementOtherLease()
        {
            var lease1 = await _loader.LoadAsync<TestAsset>("a");
            var lease2 = await _loader.LoadAsync<TestAsset>("a");

            lease1.Dispose();
            lease1.Dispose();

            Assert.That(lease2.IsValid, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(1));
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            lease2.Dispose();
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task Lease_ConcurrentDispose_ReleasesExactlyOnce()
        {
            const int leaseCount = 16;
            var leases = new AssetLease<TestAsset>[leaseCount];
            for (var i = 0; i < leaseCount; i++)
            {
                leases[i] = await _loader.LoadAsync<TestAsset>("concurrent");
            }

            Parallel.ForEach(leases, lease =>
            {
                lease.Dispose();
                lease.Dispose();
            });

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_TwoLeases_LoadsOnceCompletesCacheSynchronouslyAndReleasesAtLastLease()
        {
            var first = await _loader.LoadAsync<TestAsset>("a");
            var secondTask = _loader.LoadAsync<TestAsset>("a");

            Assert.That(secondTask.IsCompletedSuccessfully, Is.True);
            var second = await secondTask;

            Assert.That(second.Asset, Is.SameAs(first.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));

            var stats = _loader.GetStats();
            Assert.That(stats.TotalLoads, Is.EqualTo(1));
            Assert.That(stats.CacheHits, Is.EqualTo(1));
            Assert.That(stats.TotalLeaseCount, Is.EqualTo(2));

            first.Dispose();
            Assert.That(first.IsValid, Is.False);
            Assert.That(second.IsValid, Is.True);
            Assert.That(_backend.ReleasedAssets, Is.Empty);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            second.Dispose();
            Assert.That(second.IsValid, Is.False);
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.GetStats().TotalReleases, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_SameAddressWithDifferentType_LoadsSeparately()
        {
            using var lease = await _loader.LoadAsync<TestAsset>("a");
            using var other = await _loader.LoadAsync<OtherTestAsset>("a");

            Assert.That(other.Asset, Is.Not.SameAs(lease.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_backend.LoadCount<OtherTestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(2));
        }

        [Test]
        public async Task LoadAsync_DifferentCaseAddress_UsesOrdinalComparison()
        {
            using var lower = await _loader.LoadAsync<TestAsset>("asset");
            using var upper = await _loader.LoadAsync<TestAsset>("ASSET");

            Assert.That(upper.Asset, Is.Not.SameAs(lower.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("asset"), Is.EqualTo(1));
            Assert.That(_backend.LoadCount<TestAsset>("ASSET"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(2));
        }

        [Test]
        public async Task LoadAsync_ConcurrentSameKey_LoadsOnceAndTracksDedupHits()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;

            var first = _loader.LoadAsync<TestAsset>("a");
            var second = _loader.LoadAsync<TestAsset>("a");

            Assert.That(first.IsCompleted, Is.False);
            Assert.That(second.IsCompleted, Is.False);
            Assert.That(_loader.PendingCount, Is.EqualTo(1));
            Assert.That(_loader.IsPending<TestAsset>("a"), Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.GetStats().DedupHits, Is.EqualTo(1));

            gate.TrySetResult(true);

            var leaseA = await first;
            var leaseB = await second;
            Assert.That(leaseB.Asset, Is.SameAs(leaseA.Asset));
            Assert.That(_loader.PendingCount, Is.EqualTo(0));
            Assert.That(_loader.IsPending<TestAsset>("a"), Is.False);

            leaseA.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            leaseB.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_NullOrWhitespaceAddress_Throws()
        {
            Assert.ThrowsAsync<ArgumentNullException>(async () => await _loader.LoadAsync<TestAsset>(null!));
            Assert.ThrowsAsync<ArgumentException>(async () => await _loader.LoadAsync<TestAsset>(""));
            Assert.ThrowsAsync<ArgumentException>(async () => await _loader.LoadAsync<TestAsset>("   "));
            Assert.ThrowsAsync<ArgumentException>(async () => await _loader.LoadAsync<TestAsset>("\t\n"));
        }

        [Test]
        public void LoadAsync_AfterDispose_ThrowsObjectDisposedException()
        {
            _loader.Dispose();

            Assert.That(_loader.IsDisposed, Is.True);
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await _loader.LoadAsync<TestAsset>("a"));
        }

        [Test]
        public async Task LoadAsync_Failure_DoesNotCacheAndSameAddressRetrySucceeds()
        {
            var failures = new List<AssetLoadFailureEvent>();
            _loader.LoadFailed += failures.Add;
            _backend.FailOnLoad("a");

            Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("a"));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.GetStats().TotalFailures, Is.EqualTo(1));
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0].Key.Address, Is.EqualTo("a"));

            _backend.ClearFailOnLoad("a");

            using var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(lease.Asset, Is.Not.Null);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_BackendReturnsDefaultLoadedAsset_FaultsAndDoesNotCache()
        {
            _backend.ReturnDefaultLoadedAsset = true;

            Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("a"));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ReturnDefaultLoadedAsset = false;

            using var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(lease.IsValid, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_BackendReturnsDestroyedAsset_ReleasesFaultsAndDoesNotCache()
        {
            _backend.ReturnDestroyedAsset = true;

            Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("a"));
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ReturnDestroyedAsset = false;

            using var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(lease.IsValid, Is.True);
        }

        [Test]
        public async Task CachedAsset_DestroyedExternally_InvalidatesCacheAndReloads()
        {
            var first = await _loader.LoadAsync<TestAsset>("a");
            first.Asset.IsDestroyed = true;

            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var cached), Is.False);
            Assert.That(cached, Is.Null);
            Assert.That(first.IsValid, Is.False);
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            using var reloaded = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(reloaded.IsValid, Is.True);
            Assert.That(reloaded.Asset.IsDestroyed, Is.False);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));

            reloaded.Asset.IsDestroyed = true;
            using var reloadedAgain = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(reloadedAgain.IsValid, Is.True);
            Assert.That(reloaded.IsValid, Is.False);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(3));
        }

        [Test]
        public async Task LoadAsync_AlreadyCanceled_DoesNotInvokeBackendAndDoesNotCache()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var canceled = _loader.LoadAsync<TestAsset>("a", cts.Token);
            Assert.That(canceled.IsCanceled, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(0));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            using var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(lease.Asset, Is.Not.Null);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_AlreadyCanceledOnCachedKey_DoesNotAcquireLease()
        {
            var lease = await _loader.LoadAsync<TestAsset>("a");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var canceled = _loader.LoadAsync<TestAsset>("a", cts.Token);
            Assert.That(canceled.IsCanceled, Is.True);

            lease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task LoadAsync_StarterCanceled_OnlyStarterLeavesAndJoinerSucceeds()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            using var starterCts = new CancellationTokenSource();

            var starter = _loader.LoadAsync<TestAsset>("a", starterCts.Token);
            var joiner = _loader.LoadAsync<TestAsset>("a");

            starterCts.Cancel();

            Assert.That(starter.IsCanceled, Is.True);
            Assert.That(joiner.IsCompleted, Is.False);
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            gate.TrySetResult(true);

            using var joinerLease = await joiner;
            Assert.That(joinerLease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_JoinerCanceled_OnlyJoinerLeavesAndStarterSucceeds()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            using var joinerCts = new CancellationTokenSource();

            var starter = _loader.LoadAsync<TestAsset>("a");
            var joiner = _loader.LoadAsync<TestAsset>("a", joinerCts.Token);

            joinerCts.Cancel();

            Assert.That(joiner.IsCanceled, Is.True);
            Assert.That(starter.IsCompleted, Is.False);
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            gate.TrySetResult(true);

            using var starterLease = await starter;
            Assert.That(starterLease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadAsync_AllWaitersCanceled_CancelsBackendAndAllowsRetry()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            var finishedSignal = _backend.PrepareLoadFinishedSignal();
            using var firstCts = new CancellationTokenSource();
            using var secondCts = new CancellationTokenSource();

            var first = _loader.LoadAsync<TestAsset>("a", firstCts.Token);
            var second = _loader.LoadAsync<TestAsset>("a", secondCts.Token);

            firstCts.Cancel();
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            secondCts.Cancel();
            Assert.That(first.IsCanceled, Is.True);
            Assert.That(second.IsCanceled, Is.True);
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);

            gate.TrySetResult(true);
            await finishedSignal;
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(0));

            using var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(lease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
        }

        [Test]
        public async Task LoadAsync_AllWaitersCanceled_BackendCompletesAnyway_ReleasesImmediately()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            _backend.IgnoreCancellation = true;
            var releaseSignal = _backend.PrepareReleaseSignal();
            using var cts = new CancellationTokenSource();

            var task = _loader.LoadAsync<TestAsset>("a", cts.Token);
            cts.Cancel();

            Assert.That(task.IsCanceled, Is.True);
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);

            gate.TrySetResult(true);
            await releaseSignal;

            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Dispose_ReleasesAllAssetsAndInvalidatesLeases()
        {
            var releasedEvents = new List<AssetReleaseEvent>();
            _loader.AssetReleased += releasedEvents.Add;

            var leaseA = await _loader.LoadAsync<TestAsset>("a");
            var leaseB = await _loader.LoadAsync<OtherTestAsset>("a");
            var a = leaseA.Asset;
            var b = leaseB.Asset;

            _loader.Dispose();
            _loader.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EquivalentTo(new object[] { a, b }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(leaseA.IsValid, Is.False);
            Assert.That(leaseB.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() => _ = leaseA.Asset);
            Assert.DoesNotThrow(() => leaseA.Dispose());
            Assert.That(releasedEvents, Has.Count.EqualTo(2));
            Assert.That(releasedEvents[0].ReleasedByDispose, Is.True);
        }

        [Test]
        public async Task Dispose_WhenOneReleaseThrows_StillReleasesRemainingAndCancelsPending()
        {
            _backend.ThrowOnRelease("a");
            using var leaseA = await _loader.LoadAsync<TestAsset>("a");
            using var leaseB = await _loader.LoadAsync<TestAsset>("b");

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            var pending = _loader.LoadAsync<TestAsset>("c");

            Assert.Throws<InvalidOperationException>(() => _loader.Dispose());

            Assert.That(_loader.IsDisposed, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.PendingCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await pending);
        }

        [Test]
        public async Task Dispose_DuringLoad_CancelsBackendAndFaultsWaiters()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            _backend.IgnoreCancellation = true;
            var releaseSignal = _backend.PrepareReleaseSignal();

            var pending = _loader.LoadAsync<TestAsset>("a");
            _loader.Dispose();

            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await pending);

            gate.TrySetResult(true);
            await releaseSignal;

            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Events_HandlerThrowsOnLoadedOrFailed_DoesNotHangWaiter()
        {
            _loader.AssetLoaded += _ => throw new InvalidOperationException("loaded-handler-boom");
            _loader.LoadFailed += _ => throw new InvalidOperationException("failed-handler-boom");

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            var pendingSuccess = _loader.LoadAsync<TestAsset>("ok");
            gate.TrySetResult(true);

            using var lease = await pendingSuccess;
            Assert.That(lease.IsValid, Is.True);

            _backend.FailOnLoad("ng");
            Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("ng"));
        }

        [Test]
        public async Task Events_HandlerThrowsOnStatsChanged_OnCacheHit_DoesNotLeakLease()
        {
            using var first = await _loader.LoadAsync<TestAsset>("a");
            Action<AssetLoaderStats> throwingHandler = _ => throw new InvalidOperationException("stats-boom");
            _loader.StatsChanged += throwingHandler;
            try
            {
                Assert.Throws<InvalidOperationException>(() => _ = _loader.TryAcquireCached<TestAsset>("a", out _));
                Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("a"));
                Assert.Throws<InvalidOperationException>(() => _ = first.Retain());

                Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(1));
            }
            finally
            {
                _loader.StatsChanged -= throwingHandler;
            }
        }

        [Test]
        public async Task Events_ReentrantDisposeInLoadedHandler_DoesNotDeadlock()
        {
            _loader.AssetLoaded += _ => _loader.Dispose();

            var lease = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(_loader.IsDisposed, Is.True);
            Assert.That(lease.IsValid, Is.False);
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
        }

        [Test]
        public async Task LeaseRetain_CreatesIndependentLeaseAndKeepsAssetAlive()
        {
            var original = await _loader.LoadAsync<TestAsset>("shared");
            var retained = original.Retain();

            Assert.That(retained.Asset, Is.SameAs(original.Asset));
            Assert.That(retained.Address, Is.EqualTo("shared"));
            Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(2));

            original.Dispose();
            Assert.That(original.IsValid, Is.False);
            Assert.That(retained.IsValid, Is.True);
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            retained.Dispose();
            Assert.That(retained.IsValid, Is.False);
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => _ = retained.Retain());
        }

        [Test]
        public async Task TryAcquireCached_HandlesPendingFailureDisposeAndInvalidAddress()
        {
            Assert.Throws<ArgumentNullException>(() => _loader.TryAcquireCached<TestAsset>(null!, out _));
            Assert.Throws<ArgumentException>(() => _loader.TryAcquireCached<TestAsset>(" ", out _));

            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var miss), Is.False);
            Assert.That(miss, Is.Null);

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            var pending = _loader.LoadAsync<TestAsset>("a");
            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var whilePending), Is.False);
            Assert.That(whilePending, Is.Null);

            gate.TrySetResult(true);
            using var first = await pending;
            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var hit), Is.True);
            Assert.That(hit, Is.Not.Null);
            Assert.That(hit!.Asset, Is.SameAs(first.Asset));

            hit.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            _loader.Dispose();
            Assert.Throws<ObjectDisposedException>(() => _loader.TryAcquireCached<TestAsset>("a", out _));
        }

        [Test]
        public void IsLoadedAndIsPending_ValidateAddressAndReturnFalseAfterDispose()
        {
            Assert.Throws<ArgumentNullException>(() => _loader.IsLoaded<TestAsset>(null!));
            Assert.Throws<ArgumentException>(() => _loader.IsLoaded<TestAsset>(""));
            Assert.Throws<ArgumentNullException>(() => _loader.IsPending<TestAsset>(null!));
            Assert.Throws<ArgumentException>(() => _loader.IsPending<TestAsset>("   "));

            _loader.Dispose();
            Assert.That(_loader.IsLoaded<TestAsset>("a"), Is.False);
            Assert.That(_loader.IsPending<TestAsset>("a"), Is.False);
        }

        [Test]
        public async Task CopyLoadedEntries_NullThrowsAndClearsExistingItems()
        {
            Assert.Throws<ArgumentNullException>(() => _loader.CopyLoadedEntries(null!));

            var buffer = new List<AssetEntrySnapshot> { new(new AssetKey("stale", typeof(TestAsset)), 99) };
            using var lease = await _loader.LoadAsync<TestAsset>("fresh");
            _loader.CopyLoadedEntries(buffer);

            Assert.That(buffer, Has.Count.EqualTo(1));
            Assert.That(buffer[0].Key.Address, Is.EqualTo("fresh"));
            Assert.That(buffer[0].LeaseCount, Is.EqualTo(1));
        }

        private static readonly string[] _manyAddresses = { "a", "b", "c" };
        private static readonly string[] _duplicateAddresses = { "a", "a", "b" };

        [Test]
        public async Task LoadManyAsync_LoadsAllAndDisposesOnGroupDispose()
        {
            AssetLeaseGroup<TestAsset> group;
            using (group = await _loader.LoadManyAsync<TestAsset>(_manyAddresses))
            {
                Assert.That(group.Count, Is.EqualTo(3));
                Assert.That(group.IsDisposed, Is.False);
                Assert.That(group.Select(l => l.Address).ToArray(), Is.EqualTo(_manyAddresses));
                Assert.That(_loader.LoadedCount, Is.EqualTo(3));
            }

            Assert.That(group.IsDisposed, Is.True);
            Assert.DoesNotThrow(() => group.Dispose());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(3));
        }

        [Test]
        public async Task LoadManyAsync_EmptyNullCanceledAndDuplicateAddresses_Work()
        {
            Assert.ThrowsAsync<ArgumentNullException>(async () => await _loader.LoadManyAsync<TestAsset>(null!));

            using (var empty = await _loader.LoadManyAsync<TestAsset>(Array.Empty<string>()))
            {
                Assert.That(empty.Count, Is.EqualTo(0));
            }

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await _loader.LoadManyAsync<TestAsset>(Array.Empty<string>(), cts.Token)
            );
            Assert.That(_loader.GetStats().TotalCancellations, Is.EqualTo(1));

            using (var dupGroup = await _loader.LoadManyAsync<TestAsset>(_duplicateAddresses))
            {
                Assert.That(dupGroup.Count, Is.EqualTo(3));
                Assert.That(dupGroup[0].Asset, Is.SameAs(dupGroup[1].Asset));
                Assert.That(_loader.LoadedCount, Is.EqualTo(2));
                Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(3));
            }

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
        }

        [Test]
        public void LoadManyAsync_WhenOneFails_ReleasesAlreadyAcquiredLeases()
        {
            _backend.FailOnLoad("b");

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await _loader.LoadManyAsync<TestAsset>(_manyAddresses)
            );

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task LoadManyAsync_AsyncPartialFailure_RollsBackAcquiredLeases()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            _backend.FailOnLoad("b");

            var loadTask = _loader.LoadManyAsync<TestAsset>(_manyAddresses).AsTask();
            gate.TrySetResult(true);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await loadTask);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task UseAsync_ReleasesLeaseAfterActionAndOnException()
        {
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await _loader.UseAsync<TestAsset>("a", (Action<TestAsset>)null!)
            );
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await _loader.UseAsync<TestAsset, string>("a", (Func<TestAsset, string>)null!)
            );

            var result = await _loader.UseAsync<TestAsset, string>("a", asset => asset.Name.ToUpperInvariant());
            Assert.That(result, Is.EqualTo("A"));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await _loader.UseAsync<TestAsset>("b", _ => throw new InvalidOperationException("boom"))
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));

            _backend.FailOnLoad("ng");
            var invoked = false;
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await _loader.UseAsync<TestAsset>("ng", _ => invoked = true)
            );
            Assert.That(invoked, Is.False);
        }

        [Test]
        public async Task EventsAndEntriesSnapshot_WorkEndToEnd()
        {
            var loaded = new List<AssetLoadEvent>();
            var released = new List<AssetReleaseEvent>();
            var statsHistory = new List<AssetLoaderStats>();

            using var loader = new AssetLoader(_backend);
            loader.AssetLoaded += loaded.Add;
            loader.AssetReleased += released.Add;
            loader.StatsChanged += statsHistory.Add;

            using (var lease1 = await loader.LoadAsync<TestAsset>("hero"))
            using (var lease2 = await loader.LoadAsync<TestAsset>("hero"))
            {
                var entries = loader.GetLoadedEntries();
                Assert.That(entries, Has.Count.EqualTo(1));
                Assert.That(entries[0].Key, Is.EqualTo(new AssetKey("hero", typeof(TestAsset))));
                Assert.That(entries[0].LeaseCount, Is.EqualTo(2));
            }

            Assert.That(loaded, Has.Count.EqualTo(1));
            Assert.That(released, Has.Count.EqualTo(1));
            Assert.That(released[0].ReleasedByDispose, Is.False);
            Assert.That(statsHistory, Is.Not.Empty);
        }
    }
}
