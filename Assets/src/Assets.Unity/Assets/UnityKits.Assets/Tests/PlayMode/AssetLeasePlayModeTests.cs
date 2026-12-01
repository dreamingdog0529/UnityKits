#nullable enable
using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Assets.Tests
{
    /// <summary>
    /// リース（参照カウント）の基本的なライフサイクルを、シーン遷移なしで検証する。
    /// シーンの破棄と組み合わせた検証は、利用側の構成テストが担う。
    /// </summary>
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
                var leaseA = await _loader.AcquireAsync<TestAsset>("shared");
                var leaseB = await _loader.AcquireAsync<TestAsset>("shared");
                var asset = leaseA.Asset;

                Assert.That(leaseB.Asset, Is.SameAs(asset));
                Assert.That(_backend.LoadCount<TestAsset>("shared"), Is.EqualTo(1));
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));

                leaseA.Dispose();
                Assert.That(_backend.ReleasedAssets, Is.Empty, "もう一方のリースが残っている間は解放されない");

                leaseB.Dispose();
                Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
                Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator LoaderDispose_ReleasesAssetsAndInvalidatesLeases() =>
            UniTask.ToCoroutine(async () =>
            {
                var lease = await _loader.AcquireAsync<TestAsset>("owned");
                var asset = lease.Asset;

                _loader.Dispose();

                Assert.That(_backend.ReleasedAssets, Is.EqualTo(new[] { asset }));
                Assert.Throws<ObjectDisposedException>(() =>
                {
                    var _ = lease.Asset;
                });
                Assert.DoesNotThrow(() => lease.Dispose());
            });
    }
}
