using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLoaderTests
    {
        private FakeAssetBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new FakeAssetBackend();
            _loader = AssetLoader
                .Create(_backend)
                .WithNullAssetPredicate(static obj => obj is TestAsset { IsDestroyed: true })
                .Build();
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        [Test]
        public void Constructor_NullBackend_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new AssetLoader(null!));
            Assert.Throws<ArgumentNullException>(() => _ = AssetLoader.Create(null!));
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
            Assert.That(a1.GetHashCode(), Is.EqualTo(a2.GetHashCode()));
            Assert.That(a1.ToString(), Is.EqualTo("hero (TestAsset)"));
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
            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new object[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_loader.IsLoaded<TestAsset>("a"), Is.False);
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
            await Task.Delay(10);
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
            using var cts = new CancellationTokenSource();

            var task = _loader.LoadAsync<TestAsset>("a", cts.Token);
            cts.Cancel();

            Assert.That(task.IsCanceled, Is.True);
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);

            gate.TrySetResult(true);
            await Task.Delay(10);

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
        public async Task Dispose_DuringLoad_CancelsBackendAndFaultsWaiters()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _backend.NextLoadGate = gate;
            _backend.IgnoreCancellation = true;

            var pending = _loader.LoadAsync<TestAsset>("a");
            _loader.Dispose();

            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await pending);

            gate.TrySetResult(true);
            await Task.Delay(10);

            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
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
        public async Task TryAcquireCached_ReturnsTrueOnlyWhenLoaded()
        {
            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var miss), Is.False);
            Assert.That(miss, Is.Null);

            using var first = await _loader.LoadAsync<TestAsset>("a");
            Assert.That(_loader.TryAcquireCached<TestAsset>("a", out var hit), Is.True);
            Assert.That(hit, Is.Not.Null);
            Assert.That(hit!.Asset, Is.SameAs(first.Asset));

            hit.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.Empty);
        }

        private static readonly string[] _manyAddresses = { "a", "b", "c" };

        [Test]
        public async Task LoadManyAsync_LoadsAllAndDisposesOnGroupDispose()
        {
            using (var group = await _loader.LoadManyAsync<TestAsset>(_manyAddresses))
            {
                Assert.That(group.Count, Is.EqualTo(3));
                Assert.That(group[0].Address, Is.EqualTo("a"));
                Assert.That(group[1].Address, Is.EqualTo("b"));
                Assert.That(group[2].Address, Is.EqualTo("c"));
                Assert.That(_loader.LoadedCount, Is.EqualTo(3));
            }

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(3));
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
        public async Task UseAsync_ReleasesLeaseAfterActionAndOnException()
        {
            var result = await _loader.UseAsync<TestAsset, string>("a", asset => asset.Name.ToUpperInvariant());
            Assert.That(result, Is.EqualTo("A"));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await _loader.UseAsync<TestAsset>("b", _ => throw new InvalidOperationException("boom"))
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task BuilderEventsAndEntriesSnapshot_WorkEndToEnd()
        {
            var loaded = new List<AssetLoadEvent>();
            var released = new List<AssetReleaseEvent>();
            var statsHistory = new List<AssetLoaderStats>();

            using var loader = AssetLoader
                .Create(_backend)
                .OnAssetLoaded(loaded.Add)
                .OnAssetReleased(released.Add)
                .OnStatsChanged(statsHistory.Add)
                .Build();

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
