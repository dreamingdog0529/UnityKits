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
        private static readonly TimeSpan _signalTimeout = TimeSpan.FromSeconds(5);
        private static readonly string[] _twoAddresses = { "a", "b" };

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
            await finishedSignal.WaitAsync(_signalTimeout);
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
            await releaseSignal.WaitAsync(_signalTimeout);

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
            await releaseSignal.WaitAsync(_signalTimeout);

            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Events_HandlerThrowsOnLoadedOrFailed_DoesNotHangWaiter()
        {
            _loader.AssetLoaded += _ => throw new NotSupportedException("loaded-handler-boom");
            _loader.LoadFailed += _ => throw new NotSupportedException("failed-handler-boom");

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            var pendingSuccess = _loader.LoadAsync<TestAsset>("ok");
            gate.TrySetResult(true);

            using var lease = await pendingSuccess;
            Assert.That(lease.IsValid, Is.True);

            _backend.FailOnLoad("ng");
            var thrown = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await _loader.LoadAsync<TestAsset>("ng")
            );
            Assert.That(thrown!.Message, Does.Contain("Injected failure"));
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
        public void LoadManyAsync_AsyncPartialFailure_RollsBackAcquiredLeases()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            _backend.FailOnLoad("b");

            var loadTask = _loader.LoadManyAsync<TestAsset>(_manyAddresses).AsTask();
            gate.TrySetResult(true);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await loadTask.WaitAsync(_signalTimeout));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task LoadManyAsync_CanceledWhilePartiallyPending_RollsBackAcquiredLeases()
        {
            var gateB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gateC = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("b", gateB);
            _backend.SetLoadGate("c", gateC);
            using var cts = new CancellationTokenSource();

            var loadTask = _loader.LoadManyAsync<TestAsset>(_manyAddresses, cts.Token).AsTask();

            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_loader.PendingCount, Is.EqualTo(2));

            cts.Cancel();

            Assert.CatchAsync<OperationCanceledException>(async () => await loadTask.WaitAsync(_signalTimeout));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.PendingCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));

            gateB.TrySetResult(true);
            gateC.TrySetResult(true);
            await Task.Yield();
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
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

        [Test]
        public async Task LoadAsync_InvalidatedEntryReleaseThrows_DoesNotLeaveUnstartedPending()
        {
            var first = await _loader.LoadAsync<TestAsset>("a");
            first.Asset.IsDestroyed = true;
            _backend.ThrowOnRelease("a");

            Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("a"));
            Assert.That(_loader.PendingCount, Is.EqualTo(0));
            Assert.That(_loader.IsPending<TestAsset>("a"), Is.False);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ClearThrowOnRelease("a");
            using var reloaded = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(reloaded.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
        }

        [Test]
        public async Task LoadAsync_StatsChangedThrowsOnPendingLoad_RollsBackWaiterAndDoesNotLeak()
        {
            Action<AssetLoaderStats> throwingHandler = _ => throw new InvalidOperationException("stats-boom");
            _loader.StatsChanged += throwingHandler;
            try
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("sole"));
                Assert.That(_loader.PendingCount, Is.EqualTo(0));
                Assert.That(_loader.LoadedCount, Is.EqualTo(0));
                Assert.That(_backend.LoadCount<TestAsset>("sole"), Is.EqualTo(0));
            }
            finally
            {
                _loader.StatsChanged -= throwingHandler;
            }

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("shared", gate);
            var starter = _loader.LoadAsync<TestAsset>("shared");

            _loader.StatsChanged += throwingHandler;
            try
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () => await _loader.LoadAsync<TestAsset>("shared"));
            }
            finally
            {
                _loader.StatsChanged -= throwingHandler;
            }

            gate.TrySetResult(true);
            using (var starterLease = await starter)
            {
                Assert.That(starterLease.IsValid, Is.True);
                Assert.That(_loader.GetStats().TotalLeaseCount, Is.EqualTo(1));
            }

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task Lease_ConcurrentAssetReadAndDispose_NeverReturnsNull()
        {
            const int iterationCount = 256;
            const int readsPerIteration = 32;
            for (var i = 0; i < iterationCount; i++)
            {
                var lease = await _loader.LoadAsync<TestAsset>("concurrent-read");
                using var startGate = new ManualResetEventSlim(false);
                var sawNullAsset = false;

                var readerTask = Task.Run(() =>
                {
                    startGate.Wait();
                    for (var read = 0; read < readsPerIteration; read++)
                    {
                        if (lease.TryGetAsset(out var tryAsset) && tryAsset is null)
                        {
                            Volatile.Write(ref sawNullAsset, true);
                        }

                        try
                        {
                            if (lease.Asset is null)
                            {
                                Volatile.Write(ref sawNullAsset, true);
                            }
                        }
                        catch (ObjectDisposedException)
                        {
                            break;
                        }
                    }
                });

                var disposerTask = Task.Run(() =>
                {
                    startGate.Wait();
                    lease.Dispose();
                });

                startGate.Set();
                await Task.WhenAll(readerTask, disposerTask).WaitAsync(_signalTimeout);

                Assert.That(sawNullAsset, Is.False);
                Assert.That(lease.IsValid, Is.False);
            }
        }

        [Test]
        public void CancelForDispose_WhenBackendCancellationCallbackThrows_StillFaultsWaiter()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("a", gate);
            _backend.OnLoadToken = static token =>
                token.Register(static () => throw new InvalidOperationException("cancel-callback-boom"));

            try
            {
                var pending = _loader.LoadAsync<TestAsset>("a").AsTask();

                Assert.Throws<AggregateException>(() => _loader.Dispose());
                Assert.ThrowsAsync<ObjectDisposedException>(async () => await pending.WaitAsync(_signalTimeout));
            }
            finally
            {
                gate.TrySetResult(true);
            }
        }

        [Test]
        public void OnWaiterCanceled_WhenBackendCancellationCallbackThrows_StillCancelsWaiterAndRaisesStats()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("a", gate);
            _backend.OnLoadToken = static token =>
                token.Register(static () => throw new InvalidOperationException("cancel-callback-boom"));

            var statsHistory = new List<AssetLoaderStats>();
            _loader.StatsChanged += statsHistory.Add;
            using var cts = new CancellationTokenSource();

            try
            {
                var pending = _loader.LoadAsync<TestAsset>("a", cts.Token).AsTask();

                Assert.Throws<AggregateException>(() => cts.Cancel());
                Assert.That(pending.IsCanceled, Is.True);
                Assert.That(statsHistory, Is.Not.Empty);
                Assert.That(statsHistory[^1].PendingCount, Is.EqualTo(0));
                Assert.That(statsHistory[^1].TotalCancellations, Is.EqualTo(1));
            }
            finally
            {
                gate.TrySetResult(true);
            }
        }

        [Test]
        public async Task RunLoadAsync_HandlerThrowsOnLoadedOrFailed_StillRaisesStatsChangedWithoutFaulting()
        {
            var loadedStatsSignal = new TaskCompletionSource<AssetLoaderStats>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var failedStatsSignal = new TaskCompletionSource<AssetLoaderStats>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            _loader.AssetLoaded += _ => throw new NotSupportedException("loaded-handler-boom");
            _loader.LoadFailed += _ => throw new NotSupportedException("failed-handler-boom");
            _loader.StatsChanged += stats =>
            {
                if (stats.LoadedCount == 1 && stats.PendingCount == 0)
                {
                    loadedStatsSignal.TrySetResult(stats);
                }

                if (stats.TotalFailures == 1 && stats.PendingCount == 0)
                {
                    failedStatsSignal.TrySetResult(stats);
                }
            };

            var okGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("ok", okGate);
            var okTask = _loader.LoadAsync<TestAsset>("ok").AsTask();
            okGate.TrySetResult(true);

            using var okLease = await okTask.WaitAsync(_signalTimeout);
            var loadedStats = await loadedStatsSignal.Task.WaitAsync(_signalTimeout);
            Assert.That(loadedStats.LoadedCount, Is.EqualTo(1));

            var ngGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("ng", ngGate);
            _backend.FailOnLoad("ng");
            var ngTask = _loader.LoadAsync<TestAsset>("ng").AsTask();
            ngGate.TrySetResult(true);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await ngTask.WaitAsync(_signalTimeout));
            var failedStats = await failedStatsSignal.Task.WaitAsync(_signalTimeout);
            Assert.That(failedStats.TotalFailures, Is.EqualTo(1));
        }

        [Test]
        public async Task Dispose_RaceWithBackendFailureBeforeCancelForDispose_DoesNotRaiseLoadFailed()
        {
            using var cachedLease = await _loader.LoadAsync<TestAsset>("a");
            var gateB = new TaskCompletionSource<bool>();
            _backend.SetLoadGate("b", gateB);
            _backend.FailOnLoad("b");

            var failures = new List<AssetLoadFailureEvent>();
            _loader.LoadFailed += failures.Add;
            _loader.AssetReleased += releaseEvent =>
            {
                if (releaseEvent.Key.Address == "a")
                {
                    gateB.TrySetResult(true);
                }
            };

            var pendingB = _loader.LoadAsync<TestAsset>("b").AsTask();
            _loader.Dispose();

            Assert.ThrowsAsync<ObjectDisposedException>(async () => await pendingB.WaitAsync(_signalTimeout));
            Assert.That(failures, Is.Empty);
            Assert.That(_loader.GetStats().TotalFailures, Is.EqualTo(0));
        }

        [Test]
        public async Task LoadManyAsync_RollbackDeferredRelease_PostsToCapturedSynchronizationContext()
        {
            var syncContext = new RecordingSynchronizationContext();
            var gateA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.SetLoadGate("a", gateA);

            var statsCount = 0;
            Action<AssetLoaderStats> failSecondStats = _ =>
            {
                if (++statsCount == 2)
                {
                    throw new InvalidOperationException("second-load-stats-boom");
                }
            };

            Task<AssetLeaseGroup<TestAsset>> loadTask;
            var previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(syncContext);
            _loader.StatsChanged += failSecondStats;
            try
            {
                loadTask = _loader.LoadManyAsync<TestAsset>(_twoAddresses).AsTask();
            }
            finally
            {
                _loader.StatsChanged -= failSecondStats;
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }

            Assert.ThrowsAsync<InvalidOperationException>(async () => await loadTask.WaitAsync(_signalTimeout));

            await Task.Run(() => gateA.TrySetResult(true)).WaitAsync(_signalTimeout);
            await syncContext.WaitForPostCountAsync(1, _signalTimeout);

            syncContext.DrainAll();

            await syncContext.WaitForPostCountAsync(2, _signalTimeout);

            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            syncContext.DrainAll();

            Assert.That(syncContext.PostCount, Is.GreaterThanOrEqualTo(2));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
        }

        [Test]
        public void LoadManyAsync_AlreadyCanceledNonEmpty_CountsCancellationOnceAndSkipsBackend()
        {
            var statsCount = 0;
            _loader.StatsChanged += _ => statsCount++;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await _loader.LoadManyAsync<TestAsset>(_manyAddresses, cts.Token)
            );

            Assert.That(_loader.GetStats().TotalCancellations, Is.EqualTo(1));
            Assert.That(statsCount, Is.EqualTo(1));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(0));
            Assert.That(_backend.LoadCount<TestAsset>("b"), Is.EqualTo(0));
            Assert.That(_backend.LoadCount<TestAsset>("c"), Is.EqualTo(0));
        }

        [Test]
        public async Task StatsChanged_ConcurrentAndReentrantOperations_DeliverSnapshotsInLockOrder()
        {
            var reentrantHistory = new List<AssetLoaderStats>();
            var triggeredReentry = false;
            AssetLease<TestAsset>? reentrantLease = null;
            Action<AssetLoaderStats> reentrantHandler = stats =>
            {
                reentrantHistory.Add(stats);
                if (!triggeredReentry && stats.LoadedCount == 1)
                {
                    triggeredReentry = true;
                    reentrantLease = _loader.LoadAsync<TestAsset>("reentrant-b").AsTask().GetAwaiter().GetResult();
                }
            };

            _loader.StatsChanged += reentrantHandler;
            try
            {
                using var leaseA = await _loader.LoadAsync<TestAsset>("reentrant-a");
                reentrantLease?.Dispose();
            }
            finally
            {
                _loader.StatsChanged -= reentrantHandler;
            }

            Assert.That(triggeredReentry, Is.True);
            for (var i = 1; i < reentrantHistory.Count; i++)
            {
                Assert.That(
                    reentrantHistory[i].TotalLoads,
                    Is.GreaterThanOrEqualTo(reentrantHistory[i - 1].TotalLoads)
                );
                Assert.That(
                    reentrantHistory[i].TotalReleases,
                    Is.GreaterThanOrEqualTo(reentrantHistory[i - 1].TotalReleases)
                );
            }

            using var rootLease = await _loader.LoadAsync<TestAsset>("ordered");
            var concurrentHistory = new List<AssetLoaderStats>();
            Action<AssetLoaderStats> recordHandler = concurrentHistory.Add;
            _loader.StatsChanged += recordHandler;
            try
            {
                const int workerIterations = 128;
                var worker1 = Task.Run(() =>
                {
                    for (var i = 0; i < workerIterations; i++)
                    {
                        if (_loader.TryAcquireCached<TestAsset>("ordered", out var cached))
                        {
                            cached.Dispose();
                        }
                    }
                });
                var worker2 = Task.Run(() =>
                {
                    for (var i = 0; i < workerIterations; i++)
                    {
                        if (_loader.TryAcquireCached<TestAsset>("ordered", out var cached))
                        {
                            cached.Dispose();
                        }
                    }
                });

                await Task.WhenAll(worker1, worker2).WaitAsync(_signalTimeout);
            }
            finally
            {
                _loader.StatsChanged -= recordHandler;
            }

            Assert.That(concurrentHistory, Is.Not.Empty);
            for (var i = 1; i < concurrentHistory.Count; i++)
            {
                Assert.That(
                    concurrentHistory[i].CacheHits,
                    Is.GreaterThanOrEqualTo(concurrentHistory[i - 1].CacheHits)
                );
                Assert.That(
                    concurrentHistory[i].TotalReleases,
                    Is.GreaterThanOrEqualTo(concurrentHistory[i - 1].TotalReleases)
                );
            }
        }

        [Test]
        public async Task TryAcquireCached_InvalidatedEntryReleaseThrows_StillRaisesStatsChanged()
        {
            var first = await _loader.LoadAsync<TestAsset>("a");
            first.Asset.IsDestroyed = true;
            _backend.ThrowOnRelease("a");

            var statsHistory = new List<AssetLoaderStats>();
            _loader.StatsChanged += statsHistory.Add;

            Assert.Throws<InvalidOperationException>(() => _ = _loader.TryAcquireCached<TestAsset>("a", out _));
            Assert.That(statsHistory, Has.Count.EqualTo(1));
            Assert.That(statsHistory[0].LoadedCount, Is.EqualTo(0));
            Assert.That(statsHistory[0].TotalReleases, Is.EqualTo(1));
        }

        private sealed class RecordingSynchronizationContext : SynchronizationContext
        {
            private readonly object _gate = new();
            private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();
            private readonly List<(int TargetCount, TaskCompletionSource<bool> Signal)> _waiters = new();
            private int _postCount;

            public int PostCount
            {
                get
                {
                    lock (_gate)
                    {
                        return _postCount;
                    }
                }
            }

            public override void Post(SendOrPostCallback d, object? state)
            {
                List<TaskCompletionSource<bool>>? ready = null;
                lock (_gate)
                {
                    _postCount++;
                    _posted.Enqueue((d, state));
                    for (var i = _waiters.Count - 1; i >= 0; i--)
                    {
                        if (_postCount >= _waiters[i].TargetCount)
                        {
                            (ready ??= new List<TaskCompletionSource<bool>>()).Add(_waiters[i].Signal);
                            _waiters.RemoveAt(i);
                        }
                    }
                }

                if (ready is not null)
                {
                    for (var i = 0; i < ready.Count; i++)
                    {
                        ready[i].TrySetResult(true);
                    }
                }
            }

            public Task<bool> WaitForPostCountAsync(int targetCount, TimeSpan timeout)
            {
                TaskCompletionSource<bool> signal;
                lock (_gate)
                {
                    if (_postCount >= targetCount)
                    {
                        return Task.FromResult(true);
                    }

                    signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _waiters.Add((targetCount, signal));
                }

                return signal.Task.WaitAsync(timeout);
            }

            public void DrainAll()
            {
                while (true)
                {
                    (SendOrPostCallback Callback, object? State) item;
                    lock (_gate)
                    {
                        if (_posted.Count == 0)
                        {
                            return;
                        }

                        item = _posted.Dequeue();
                    }

                    item.Callback(item.State);
                }
            }
        }
    }
}
