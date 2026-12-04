using System;
using System.Threading;
using Cysharp.Threading.Tasks;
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
            _loader = new AssetLoader(_backend);
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        [Test]
        public void Constructor_DefaultOrNullBackend_SucceedsAndUsesDefaultAddressablesBackend()
        {
            using var defaultLoader = new AssetLoader();
            using var nullLoader = new AssetLoader(null);

            Assert.That(defaultLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(nullLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(AddressablesAssetBackend.Default, Is.Not.Null);
            Assert.That(AddressablesAssetBackend.Default, Is.SameAs(AddressablesAssetBackend.Default));
            Assert.That(new AddressablesAssetBackend(), Is.Not.Null);
        }

        [Test]
        public void LoadedAsset_NullAsset_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new LoadedAsset<TestAsset>(null!));
        }

        [Test]
        public void LoadedAsset_Release_InvokesDelegateAndHandlesNullRelease()
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<TestAsset>();
            try
            {
                var releaseCount = 0;
                var loaded = new LoadedAsset<TestAsset>(asset, () => releaseCount++);
                Assert.That(loaded.Asset, Is.SameAs(asset));

                loaded.Release();
                Assert.That(releaseCount, Is.EqualTo(1));

                var noRelease = new LoadedAsset<TestAsset>(asset);
                Assert.DoesNotThrow(() => noRelease.Release());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void LoadAsync_ReturnsLeaseAndDisposeReleasesAsset()
        {
            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var asset = lease.Asset;

            Assert.That(asset, Is.Not.Null);
            Assert.That(lease.IsValid, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            lease.Dispose();

            Assert.That(lease.IsValid, Is.False);
            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_TwoLeases_LoadsOnceCompletesCacheSynchronouslyAndReleasesAtLastLease()
        {
            var first = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var secondTask = _loader.LoadAsync<TestAsset>("a");

            Assert.That(secondTask.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var second = secondTask.GetAwaiter().GetResult();

            Assert.That(second.Asset, Is.SameAs(first.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));

            first.Dispose();
            Assert.That(first.IsValid, Is.False);
            Assert.That(second.IsValid, Is.True);
            Assert.That(_backend.ReleasedAssets, Is.Empty);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            second.Dispose();
            Assert.That(second.IsValid, Is.False);
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_SameAddressWithDifferentType_LoadsSeparately()
        {
            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var other = _loader.LoadAsync<OtherTestAsset>("a").GetAwaiter().GetResult();

            Assert.That(other.Asset, Is.Not.SameAs(lease.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_backend.LoadCount<OtherTestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(2));

            lease.Dispose();
            other.Dispose();
        }

        [Test]
        public void LoadAsync_DifferentCaseAddress_UsesOrdinalComparison()
        {
            var lower = _loader.LoadAsync<TestAsset>("asset").GetAwaiter().GetResult();
            var upper = _loader.LoadAsync<TestAsset>("ASSET").GetAwaiter().GetResult();

            Assert.That(upper.Asset, Is.Not.SameAs(lower.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("asset"), Is.EqualTo(1));
            Assert.That(_backend.LoadCount<TestAsset>("ASSET"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(2));

            lower.Dispose();
            upper.Dispose();
        }

        [Test]
        public void LoadAsync_ConcurrentSameKey_LoadsOnce()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var first = _loader.LoadAsync<TestAsset>("a");
            var second = _loader.LoadAsync<TestAsset>("a");

            Assert.That(first.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));

            gate.TrySetResult();

            var leaseA = first.GetAwaiter().GetResult();
            var leaseB = second.GetAwaiter().GetResult();
            Assert.That(leaseB.Asset, Is.SameAs(leaseA.Asset));

            leaseA.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            leaseB.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_NullAddress_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _loader.LoadAsync<TestAsset>(null!));
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("\t\n")]
        public void LoadAsync_EmptyOrWhitespaceAddress_ThrowsArgumentException(string address)
        {
            Assert.Throws<ArgumentException>(() => _loader.LoadAsync<TestAsset>(address));
        }

        [Test]
        public void LoadAsync_AfterDispose_ThrowsObjectDisposedException()
        {
            _loader.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _loader.LoadAsync<TestAsset>("a"));
        }

        [Test]
        public void LoadAsync_Failure_DoesNotCacheAndSameAddressRetrySucceeds()
        {
            _backend.FailOnLoad("a");

            var failed = _loader.LoadAsync<TestAsset>("a");
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ClearFailOnLoad("a");

            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(lease.Asset, Is.Not.Null);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            lease.Dispose();
        }

        [Test]
        public void LoadAsync_BackendReturnsDefaultLoadedAsset_FaultsAndDoesNotCache()
        {
            _backend.ReturnDefaultLoadedAsset = true;

            var failed = _loader.LoadAsync<TestAsset>("a");
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ReturnDefaultLoadedAsset = false;

            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(lease.IsValid, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            lease.Dispose();
        }

        [Test]
        public void LoadAsync_BackendReturnsDestroyedAsset_ReleasesFaultsAndDoesNotCache()
        {
            _backend.ReturnDestroyedAsset = true;

            var failed = _loader.LoadAsync<TestAsset>("a");
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            _backend.ReturnDestroyedAsset = false;

            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(lease.IsValid, Is.True);
            lease.Dispose();
        }

        [Test]
        public void LoadAsync_AlreadyCanceled_DoesNotInvokeBackendAndDoesNotCache()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var canceled = _loader.LoadAsync<TestAsset>("a", cts.Token);
            Assert.That(canceled.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(0));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(lease.Asset, Is.Not.Null);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            lease.Dispose();
        }

        [Test]
        public void LoadAsync_AlreadyCanceledOnCachedKey_DoesNotAcquireLease()
        {
            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var canceled = _loader.LoadAsync<TestAsset>("a", cts.Token);
            Assert.That(canceled.Status, Is.EqualTo(UniTaskStatus.Canceled));

            lease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_StarterCanceled_OnlyStarterLeavesAndJoinerSucceeds()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            using var starterCts = new CancellationTokenSource();

            var starter = _loader.LoadAsync<TestAsset>("a", starterCts.Token);
            var joiner = _loader.LoadAsync<TestAsset>("a");

            starterCts.Cancel();

            Assert.That(starter.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(joiner.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            gate.TrySetResult();

            Assert.That(joiner.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var joinerLease = joiner.GetAwaiter().GetResult();
            Assert.That(joinerLease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            joinerLease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_JoinerCanceled_OnlyJoinerLeavesAndStarterSucceeds()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            using var joinerCts = new CancellationTokenSource();

            var starter = _loader.LoadAsync<TestAsset>("a");
            var joiner = _loader.LoadAsync<TestAsset>("a", joinerCts.Token);

            joinerCts.Cancel();

            Assert.That(joiner.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(starter.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            gate.TrySetResult();

            Assert.That(starter.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var starterLease = starter.GetAwaiter().GetResult();
            Assert.That(starterLease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            starterLease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_AllWaitersCanceled_CancelsBackendAndAllowsRetry()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            using var firstCts = new CancellationTokenSource();
            using var secondCts = new CancellationTokenSource();

            var first = _loader.LoadAsync<TestAsset>("a", firstCts.Token);
            var second = _loader.LoadAsync<TestAsset>("a", secondCts.Token);

            firstCts.Cancel();
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.False);

            secondCts.Cancel();
            Assert.That(first.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);

            gate.TrySetResult();
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(0));

            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(lease.IsValid, Is.True);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
            lease.Dispose();
        }

        [Test]
        public void LoadAsync_AllWaitersCanceled_BackendCompletesAnyway_ReleasesImmediately()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            _backend.IgnoreCancellation = true;
            using var cts = new CancellationTokenSource();

            var task = _loader.LoadAsync<TestAsset>("a", cts.Token);
            cts.Cancel();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);

            gate.TrySetResult();

            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_ReleasesAllAssets()
        {
            var leaseA = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var leaseB = _loader.LoadAsync<OtherTestAsset>("a").GetAwaiter().GetResult();
            var a = leaseA.Asset;
            var b = leaseB.Asset;

            _loader.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EquivalentTo(new UnityEngine.Object[] { a, b }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(leaseA.IsValid, Is.False);
            Assert.That(leaseB.IsValid, Is.False);
        }

        [Test]
        public void Dispose_DuringLoad_CancelsBackendAndFaultsWaiters()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var task = _loader.LoadAsync<TestAsset>("a");
            _loader.Dispose();

            Assert.That(_backend.LastCancellationToken.IsCancellationRequested, Is.True);
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<ObjectDisposedException>(() => task.GetAwaiter().GetResult());

            gate.TrySetResult();

            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(0));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_DuringLoad_BackendCompletesAnyway_ReleasesLoadedAsset()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            _backend.IgnoreCancellation = true;

            var task = _loader.LoadAsync<TestAsset>("a");
            _loader.Dispose();
            gate.TrySetResult();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<ObjectDisposedException>(() => task.GetAwaiter().GetResult());
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_WithOutstandingLease_ReleasesImmediatelyAndInvalidatesLease()
        {
            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var asset = lease.Asset;

            _loader.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.That(lease.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() =>
            {
                var _ = lease.Asset;
            });
            Assert.DoesNotThrow(() => lease.Dispose());
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
        }

        [Test]
        public void LoadAsync_ConcurrentWaiters_FirstLeaseDisposedDuringCompletion_KeepsSecondLeaseAlive()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var first = _loader.LoadAsync<TestAsset>("a");
            var second = _loader.LoadAsync<TestAsset>("a");

            DisposeWhenCompleted(first).Forget();

            gate.TrySetResult();

            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var secondLease = second.GetAwaiter().GetResult();
            Assert.That(_backend.ReleasedAssets, Is.Empty, "もう一方のリースが残っている間は解放されない");
            Assert.That(secondLease.IsValid, Is.True);
            Assert.That(secondLease.Asset, Is.Not.Null);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            secondLease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_ConcurrentWaiters_LoaderDisposedDuringFirstCompletion_InvalidatesSecondWithoutLeak()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var first = _loader.LoadAsync<TestAsset>("a");
            var second = _loader.LoadAsync<TestAsset>("a");

            DisposeLoaderWhenCompleted(first, _loader).Forget();

            gate.TrySetResult();

            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var secondLease = second.GetAwaiter().GetResult();
            Assert.That(secondLease.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() =>
            {
                var _ = secondLease.Asset;
            });
            Assert.DoesNotThrow(() => secondLease.Dispose());
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_FailedLoad_RetryRegisteredDuringCompletion_IsNotRemovedByOtherWaiter()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            _backend.FailOnLoad("a");

            var first = _loader.LoadAsync<TestAsset>("a");
            var second = _loader.LoadAsync<TestAsset>("a");

            UniTaskCompletionSource? retryGate = null;
            UniTask<AssetLease<TestAsset>>? retry = null;
            var firstFaulted = false;
            RetryWhenFaulted(first, () =>
                {
                    firstFaulted = true;
                    _backend.ClearFailOnLoad("a");
                    retryGate = new UniTaskCompletionSource();
                    _backend.NextLoadGate = retryGate;
                    retry = _loader.LoadAsync<TestAsset>("a");
                })
                .Forget();

            gate.TrySetResult();

            Assert.That(firstFaulted, Is.True);
            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.That(retry, Is.Not.Null);
            Assert.That(retry!.Value.Status, Is.EqualTo(UniTaskStatus.Pending));

            var third = _loader.LoadAsync<TestAsset>("a");
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2), "再試行のロードへ相乗りし、実ロードは重ならない");

            retryGate!.TrySetResult();

            var retryLease = retry.Value.GetAwaiter().GetResult();
            var thirdLease = third.GetAwaiter().GetResult();
            Assert.That(thirdLease.Asset, Is.SameAs(retryLease.Asset));

            retryLease.Dispose();
            thirdLease.Dispose();
        }

        [Test]
        public void LoadAsync_AllWaitersCanceled_RetryRegisteredDuringCancellation_IsNotRemovedByOldBackend()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            using var cts = new CancellationTokenSource();

            var first = _loader.LoadAsync<TestAsset>("a", cts.Token);

            UniTaskCompletionSource? retryGate = null;
            UniTask<AssetLease<TestAsset>>? retry = null;
            RetryWhenFaulted(first, () =>
                {
                    retryGate = new UniTaskCompletionSource();
                    _backend.NextLoadGate = retryGate;
                    retry = _loader.LoadAsync<TestAsset>("a");
                })
                .Forget();

            cts.Cancel();
            gate.TrySetResult();

            Assert.That(retry, Is.Not.Null);
            Assert.That(retry!.Value.Status, Is.EqualTo(UniTaskStatus.Pending));

            var joined = _loader.LoadAsync<TestAsset>("a");
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));

            retryGate!.TrySetResult();

            var retryLease = retry.Value.GetAwaiter().GetResult();
            var joinedLease = joined.GetAwaiter().GetResult();
            Assert.That(joinedLease.Asset, Is.SameAs(retryLease.Asset));

            retryLease.Dispose();
            joinedLease.Dispose();
        }

        [Test]
        public void Lease_AccessAfterDispose_ThrowsAndSecondDisposeIsNoOp()
        {
            var lease = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            lease.Dispose();

            Assert.That(lease.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() =>
            {
                var _ = lease.Asset;
            });
            Assert.DoesNotThrow(() => lease.Dispose());
            Assert.That(_backend.ReleaseInvocationCount, Is.EqualTo(1));
        }

        private static async UniTaskVoid DisposeWhenCompleted(UniTask<AssetLease<TestAsset>> task)
        {
            var lease = await task;
            lease.Dispose();
        }

        private static async UniTaskVoid DisposeLoaderWhenCompleted(UniTask<AssetLease<TestAsset>> task, AssetLoader loader)
        {
            await task;
            loader.Dispose();
        }

        private static async UniTaskVoid RetryWhenFaulted(UniTask<AssetLease<TestAsset>> task, Action retry)
        {
            try
            {
                await task;
            }
            catch
            {
                retry();
            }
        }
    }
}
