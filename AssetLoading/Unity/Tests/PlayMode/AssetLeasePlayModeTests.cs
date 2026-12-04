using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLeasePlayModeTests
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

        [UnityTest]
        public IEnumerator Leases_ShareOneLoadAndReleaseWithLastLease() =>
            UniTask.ToCoroutine(async () =>
            {
                var leaseA = await _loader.LoadAsync<TestAsset>("shared");
                var leaseB = await _loader.LoadAsync<TestAsset>("shared");
                var asset = leaseA.Asset;

                Assert.That(leaseA.IsValid, Is.True);
                Assert.That(leaseB.IsValid, Is.True);
                Assert.That(leaseB.Asset, Is.SameAs(asset));
                Assert.That(_backend.LoadCount<TestAsset>("shared"), Is.EqualTo(1));
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));

                leaseA.Dispose();
                Assert.That(leaseA.IsValid, Is.False);
                Assert.That(leaseB.IsValid, Is.True);
                Assert.That(_backend.ReleasedAssets, Is.Empty, "もう一方のリースが残っている間は解放されない");

                leaseB.Dispose();
                Assert.That(leaseB.IsValid, Is.False);
                Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
                Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator LoaderDispose_ReleasesAssetsAndInvalidatesLeases() =>
            UniTask.ToCoroutine(async () =>
            {
                var lease = await _loader.LoadAsync<TestAsset>("owned");
                var asset = lease.Asset;

                _loader.Dispose();

                Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
                Assert.That(lease.IsValid, Is.False);
                Assert.Throws<ObjectDisposedException>(() =>
                {
                    var _ = lease.Asset;
                });
                Assert.DoesNotThrow(() => lease.Dispose());
            });

        [UnityTest]
        public IEnumerator StarterCanceled_JoinerStillReceivesValidLease() =>
            UniTask.ToCoroutine(async () =>
            {
                var gate = new UniTaskCompletionSource();
                _backend.NextLoadGate = gate;
                using var starterCts = new CancellationTokenSource();

                var starterTask = _loader.LoadAsync<TestAsset>("shared", starterCts.Token);
                var joinerTask = _loader.LoadAsync<TestAsset>("shared");

                await UniTask.NextFrame();
                starterCts.Cancel();
                Assert.That(starterTask.Status, Is.EqualTo(UniTaskStatus.Canceled));

                gate.TrySetResult();

                using var joinerLease = await joinerTask;
                Assert.That(joinerLease.IsValid, Is.True);
                Assert.That(joinerLease.Asset, Is.Not.Null);
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            });
    }
}
