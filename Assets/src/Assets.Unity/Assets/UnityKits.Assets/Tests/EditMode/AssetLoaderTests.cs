#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Assets;

namespace UnityKits.Assets.Tests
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
        public void LoadAsync_ReturnsAssetAndCachesSecondLoad()
        {
            var first = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var second = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();

            Assert.That(second, Is.SameAs(first));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public void LoadAsync_SameAddressWithDifferentType_LoadsSeparately()
        {
            var asset = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var other = _loader.LoadAsync<OtherTestAsset>("a").GetAwaiter().GetResult();

            Assert.That(asset, Is.Not.SameAs(other));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_backend.LoadCount<OtherTestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(2));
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

            Assert.That(first.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(second.GetAwaiter().GetResult(), Is.SameAs(first.GetAwaiter().GetResult()));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public void LoadAsync_Failure_DoesNotCacheAndRetrySucceeds()
        {
            _backend.FailOnLoad("bad");

            var failed = _loader.LoadAsync<TestAsset>("bad");
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            var retried = _loader.LoadAsync<TestAsset>("good").GetAwaiter().GetResult();
            Assert.That(retried, Is.Not.Null);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public void LoadAsync_Cancelled_DoesNotCache()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var cancelled = _loader.LoadAsync<TestAsset>("a", cts.Token);
            Assert.That(cancelled.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            var loaded = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
        }

        [Test]
        public void LoadAsync_JoinerCancellation_DoesNotAffectSharedLoad()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var starter = _loader.LoadAsync<TestAsset>("a");
            using var joinerCts = new CancellationTokenSource();
            var joiner = _loader.LoadAsync<TestAsset>("a", joinerCts.Token);

            joinerCts.Cancel();
            gate.TrySetResult();

            Assert.That(starter.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(joiner.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(joiner.GetAwaiter().GetResult(), Is.SameAs(starter.GetAwaiter().GetResult()));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public void Release_DuringLoad_ReturnsFalseAndLoadCompletes()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var loading = _loader.LoadAsync<TestAsset>("a");
            Assert.That(_loader.Release<TestAsset>("a"), Is.False);

            gate.TrySetResult();

            Assert.That(loading.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
        }

        [Test]
        public void LoadAsync_EmptyAddress_Throws()
        {
            var task = _loader.LoadAsync<TestAsset>("");
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<ArgumentException>(() => task.GetAwaiter().GetResult());
        }

        [Test]
        public void Release_CachedAsset_ReleasesAndEvicts()
        {
            var asset = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();

            var released = _loader.Release<TestAsset>("a");

            Assert.That(released, Is.True);
            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));

            var reloaded = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            Assert.That(reloaded, Is.Not.SameAs(asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2));
        }

        [Test]
        public void Release_NotCached_ReturnsFalse()
        {
            Assert.That(_loader.Release<TestAsset>("missing"), Is.False);
            Assert.That(_backend.ReleasedAssets, Is.Empty);
        }

        [Test]
        public void ReleaseAll_ReleasesEverything()
        {
            var a = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var b = _loader.LoadAsync<TestAsset>("b").GetAwaiter().GetResult();

            _loader.ReleaseAll();

            Assert.That(_backend.ReleasedAssets, Is.EquivalentTo(new UnityEngine.Object[] { a, b }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_ReleasesAllAssets()
        {
            var a = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var b = _loader.LoadAsync<OtherTestAsset>("a").GetAwaiter().GetResult();

            _loader.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EquivalentTo(new UnityEngine.Object[] { a, b }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_DuringLoad_ReleasesLoadedAssetAndFaults()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var task = _loader.LoadAsync<TestAsset>("a");
            _loader.Dispose();
            gate.TrySetResult();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<ObjectDisposedException>(() => task.GetAwaiter().GetResult());
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_AfterDispose_Throws()
        {
            _loader.Dispose();

            var task = _loader.LoadAsync<TestAsset>("a");
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<ObjectDisposedException>(() => task.GetAwaiter().GetResult());
        }

        [Test]
        public void Release_AfterDispose_Throws()
        {
            _loader.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _loader.Release<TestAsset>("a"));
            Assert.Throws<ObjectDisposedException>(() => _loader.ReleaseAll());
        }

        [Test]
        public void AcquireAsync_ReturnsLeaseAndDisposeReleasesAsset()
        {
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();
            var asset = lease.Asset;

            Assert.That(asset, Is.Not.Null);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            lease.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void AcquireAsync_TwoLeases_LoadsOnceAndReleasesAtLastLease()
        {
            var first = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();
            var second = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();

            Assert.That(second.Asset, Is.SameAs(first.Asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));

            first.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.Empty);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            second.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void AcquireAsync_ConcurrentSameKey_LoadsOnce()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var first = _loader.AcquireAsync<TestAsset>("a");
            var second = _loader.AcquireAsync<TestAsset>("a");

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
        public void AcquireAsync_Failure_DoesNotCache()
        {
            _backend.FailOnLoad("bad");

            var failed = _loader.AcquireAsync<TestAsset>("bad");
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void LoadAsync_ThenRelease_LeaseKeepsAssetAlive()
        {
            var asset = _loader.LoadAsync<TestAsset>("a").GetAwaiter().GetResult();
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();

            Assert.That(lease.Asset, Is.SameAs(asset));
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(1));

            Assert.That(_loader.Release<TestAsset>("a"), Is.True);
            Assert.That(_backend.ReleasedAssets, Is.Empty);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            lease.Dispose();
            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Release_LeaseOnlyEntry_ReturnsFalse()
        {
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();

            Assert.That(_loader.Release<TestAsset>("a"), Is.False);
            Assert.That(_backend.ReleasedAssets, Is.Empty);

            lease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
        }

        [Test]
        public void ReleaseAll_WithOutstandingLease_DefersRelease()
        {
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();
            var loaded = _loader.LoadAsync<TestAsset>("b").GetAwaiter().GetResult();

            _loader.ReleaseAll();

            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { loaded }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            lease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(2));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_WithOutstandingLease_ReleasesImmediatelyAndInvalidatesLease()
        {
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();
            var asset = lease.Asset;

            _loader.Dispose();

            Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
            Assert.Throws<ObjectDisposedException>(() =>
            {
                var _ = lease.Asset;
            });

            Assert.DoesNotThrow(() => lease.Dispose());
        }

        [Test]
        public void AcquireAsync_ConcurrentWaiters_FirstLeaseDisposedDuringCompletion_KeepsSecondLeaseAlive()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;

            var first = _loader.AcquireAsync<TestAsset>("a");
            var second = _loader.AcquireAsync<TestAsset>("a");

            DisposeWhenCompleted(first).Forget();

            gate.TrySetResult();

            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var secondLease = second.GetAwaiter().GetResult();
            Assert.That(_backend.ReleasedAssets, Is.Empty, "もう一方のリースが残っている間は解放されない");
            Assert.That(secondLease.Asset, Is.Not.Null);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            secondLease.Dispose();
            Assert.That(_backend.ReleasedAssets, Has.Count.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void AcquireAsync_CancelledLoad_RetryRegisteredDuringCompletion_IsNotRemovedByOtherWaiter()
        {
            var gate = new UniTaskCompletionSource();
            _backend.NextLoadGate = gate;
            using var cts = new CancellationTokenSource();

            var first = _loader.AcquireAsync<TestAsset>("a", cts.Token);
            var second = _loader.AcquireAsync<TestAsset>("a");

            UniTaskCompletionSource? retryGate = null;
            UniTask<IAssetLease<TestAsset>>? retry = null;
            var firstFaulted = false;
            RetryWhenFaulted(first, () =>
                {
                    firstFaulted = true;
                    retryGate = new UniTaskCompletionSource();
                    _backend.NextLoadGate = retryGate;
                    retry = _loader.AcquireAsync<TestAsset>("a");
                })
                .Forget();

            cts.Cancel();
            gate.TrySetResult();

            Assert.That(firstFaulted, Is.True);
            Assert.That(second.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.That(retry, Is.Not.Null);
            Assert.That(retry!.Value.Status, Is.EqualTo(UniTaskStatus.Pending));

            var third = _loader.AcquireAsync<TestAsset>("a");
            Assert.That(_backend.LoadCount<TestAsset>("a"), Is.EqualTo(2), "再試行のロードへ相乗りし、実ロードは重ならない");

            retryGate!.TrySetResult();

            var retryLease = retry.Value.GetAwaiter().GetResult();
            var thirdLease = third.GetAwaiter().GetResult();
            Assert.That(thirdLease.Asset, Is.SameAs(retryLease.Asset));

            retryLease.Dispose();
            thirdLease.Dispose();
        }

        private static async UniTaskVoid DisposeWhenCompleted(UniTask<IAssetLease<TestAsset>> task)
        {
            var lease = await task;
            lease.Dispose();
        }

        private static async UniTaskVoid RetryWhenFaulted(UniTask<IAssetLease<TestAsset>> task, Action retry)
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

        [Test]
        public void Lease_AccessAfterDispose_Throws()
        {
            var lease = _loader.AcquireAsync<TestAsset>("a").GetAwaiter().GetResult();
            lease.Dispose();

            Assert.Throws<ObjectDisposedException>(() =>
            {
                var _ = lease.Asset;
            });
        }
    }
}
