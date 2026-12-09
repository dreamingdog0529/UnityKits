using System;
using System.Text.Json;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Pooling.Debug;

namespace UnityKits.Pooling.Debug.Tests.EditMode
{
    public sealed class PoolingDebugEditModeTests
    {
        private sealed class BulletItem { }

        [Test]
        public void BindDebug_InvalidArguments_Throw()
        {
            using var pool = ObjectPool.Create<BulletItem>().Build();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() =>
                _ = PoolingDebugExtensions.BindDebug<BulletItem>(null!, hub, "bullets")
            );
            Assert.Throws<ArgumentNullException>(() => _ = pool.BindDebug(null!, "bullets"));
            Assert.Throws<ArgumentNullException>(() => _ = pool.BindDebug(hub, null!));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, ""));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, "   "));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, "bullets", sectionName: ""));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, "bullets", sectionName: "   "));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, "bullets", controlPrefix: ""));
            Assert.Throws<ArgumentException>(() => _ = pool.BindDebug(hub, "bullets", controlPrefix: "   "));
        }

        [Test]
        public void BindDebug_RegistersDefaultAndCustomNamesAndUnregistersOnDispose()
        {
            using var poolA = ObjectPool.Create<BulletItem>().Build();
            using var poolB = ObjectPool.Create<BulletItem>().Build();
            using var hub = SignalHost.Create().Build();

            var defaultBinding = poolA.BindDebug(hub, "bullets");
            var customBinding = poolB.BindDebug(
                hub,
                "missiles",
                sectionName: "custom.section",
                controlPrefix: "custom.ctrl"
            );

            Assert.That(hub.TryGetSection("pooling.bullets", out _), Is.True);
            Assert.That(hub.TryGetNode("pooling.bullets.clear", out _), Is.True);
            Assert.That(hub.TryGetSection("custom.section", out _), Is.True);
            Assert.That(hub.TryGetNode("custom.ctrl.clear", out _), Is.True);

            defaultBinding.Dispose();
            Assert.That(hub.TryGetSection("pooling.bullets", out _), Is.False);
            Assert.That(hub.TryGetNode("pooling.bullets.clear", out _), Is.False);
            Assert.That(hub.TryGetSection("custom.section", out _), Is.True);

            customBinding.Dispose();
            Assert.That(hub.TryGetSection("custom.section", out _), Is.False);
            Assert.That(hub.TryGetNode("custom.ctrl.clear", out _), Is.False);
        }

        [Test]
        public void CaptureSnapshot_ExposesAllTwelveFieldsForBoundedAndUnboundedPools()
        {
            using var unboundedPool = ObjectPool.Create<BulletItem>().WithMaxCapacity(16).WithPrewarm(2).Build();
            using var boundedPool = ObjectPool
                .Create<BulletItem>()
                .WithMaxCapacity(8)
                .WithMaxActive(3)
                .WithPrewarm(2)
                .Build();

            using var hub = SignalHost.Create().Build();
            using var bindingA = unboundedPool.BindDebug(hub, "unbounded");
            using var bindingB = boundedPool.BindDebug(hub, "bounded");

            var handle = boundedPool.Rent();
            var h2 = boundedPool.Rent();
            h2.Return();
            boundedPool.TrimExcess(0);

            hub.TryGetSection("pooling.unbounded", out var unboundedSnapshot);
            Assert.That(unboundedSnapshot, Is.Not.Null);
            Assert.That(unboundedSnapshot!.Data.HasValue, Is.True);
            var unboundedData = unboundedSnapshot.Data!.Value;
            Assert.That(unboundedData.GetProperty("poolName").GetString(), Is.EqualTo("unbounded"));
            Assert.That(unboundedData.GetProperty("itemType").GetString(), Is.EqualTo(nameof(BulletItem)));
            Assert.That(unboundedData.GetProperty("isDisposed").GetBoolean(), Is.False);
            Assert.That(unboundedData.GetProperty("countActive").GetInt32(), Is.EqualTo(0));
            Assert.That(unboundedData.GetProperty("countInactive").GetInt32(), Is.EqualTo(2));
            Assert.That(unboundedData.GetProperty("countAll").GetInt32(), Is.EqualTo(2));
            Assert.That(unboundedData.GetProperty("maxCapacity").GetInt32(), Is.EqualTo(16));
            Assert.That(unboundedData.GetProperty("maxActive").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(unboundedData.GetProperty("peakActive").GetInt32(), Is.EqualTo(0));
            Assert.That(unboundedData.GetProperty("totalRented").GetInt64(), Is.EqualTo(0));
            Assert.That(unboundedData.GetProperty("totalCreated").GetInt64(), Is.EqualTo(2));
            Assert.That(unboundedData.GetProperty("totalDestroyed").GetInt64(), Is.EqualTo(0));

            hub.TryGetSection("pooling.bounded", out var boundedSnapshot);
            Assert.That(boundedSnapshot, Is.Not.Null);
            var boundedData = boundedSnapshot!.Data!.Value;
            Assert.That(boundedData.GetProperty("poolName").GetString(), Is.EqualTo("bounded"));
            Assert.That(boundedData.GetProperty("itemType").GetString(), Is.EqualTo(nameof(BulletItem)));
            Assert.That(boundedData.GetProperty("isDisposed").GetBoolean(), Is.False);
            Assert.That(boundedData.GetProperty("countActive").GetInt32(), Is.EqualTo(1));
            Assert.That(boundedData.GetProperty("countInactive").GetInt32(), Is.EqualTo(0));
            Assert.That(boundedData.GetProperty("countAll").GetInt32(), Is.EqualTo(1));
            Assert.That(boundedData.GetProperty("maxCapacity").GetInt32(), Is.EqualTo(8));
            Assert.That(boundedData.GetProperty("maxActive").GetInt32(), Is.EqualTo(3));
            Assert.That(boundedData.GetProperty("peakActive").GetInt32(), Is.EqualTo(2));
            Assert.That(boundedData.GetProperty("totalRented").GetInt64(), Is.EqualTo(2));
            Assert.That(boundedData.GetProperty("totalCreated").GetInt64(), Is.EqualTo(2));
            Assert.That(boundedData.GetProperty("totalDestroyed").GetInt64(), Is.EqualTo(1));

            handle.Return();
        }

        [Test]
        public void ClearControl_InteractabilityExecutionAndDisposeSafety()
        {
            var pool = ObjectPool.Create<BulletItem>().WithMaxCapacity(4).Build();
            using var hub = SignalHost.Create().Build();
            using var binding = pool.BindDebug(hub, "bullets");

            Assert.That(hub.TryGetNode("pooling.bullets.clear", out var clearNode), Is.True);
            Assert.That(clearNode!.Kind, Is.EqualTo(SignalNodeKind.Button));
            Assert.That(clearNode.IsEnabled, Is.False);

            var notReadyResult = hub.Invoke("pooling.bullets.clear");
            Assert.That(notReadyResult.IsSuccess, Is.False);
            Assert.That(notReadyResult.Result.ErrorCode, Is.EqualTo("NodeDisabled"));

            pool.Prewarm(2);
            Assert.That(hub.TryGetNode("pooling.bullets.clear", out clearNode) && clearNode!.IsEnabled, Is.True);

            var clearResult = hub.Invoke("pooling.bullets.clear");
            Assert.That(clearResult.IsSuccess, Is.True);
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(hub.TryGetNode("pooling.bullets.clear", out clearNode) && !clearNode!.IsEnabled, Is.True);

            pool.Prewarm(1);
            pool.Dispose();

            Assert.That(hub.TryGetNode("pooling.bullets.clear", out clearNode) && !clearNode!.IsEnabled, Is.True);
            Assert.DoesNotThrow(() =>
            {
                var afterDisposeHub = hub.Invoke("pooling.bullets.clear");
                Assert.That(afterDisposeHub.IsSuccess, Is.False);
                Assert.That(afterDisposeHub.Result.ErrorCode, Is.EqualTo("NodeDisabled"));
            });

            Assert.That(hub.TryGetSection("pooling.bullets", out var disposedSnapshotSec), Is.True);
            var disposedSnapshot = disposedSnapshotSec!.Data!.Value;
            Assert.That(disposedSnapshot.GetProperty("isDisposed").GetBoolean(), Is.True);
        }
    }
}
