using System;
using System.Text.Json;
using NUnit.Framework;
using UnityKits.Debug;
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
            var hub = new DebugHub();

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
            var hub = new DebugHub();

            var defaultBinding = poolA.BindDebug(hub, "bullets");
            var customBinding = poolB.BindDebug(
                hub,
                "missiles",
                sectionName: "custom.section",
                controlPrefix: "custom.ctrl"
            );

            Assert.That(hub.CaptureSection("pooling.bullets"), Is.Not.Null);
            Assert.That(hub.Controls.Contains("pooling.bullets.clear"), Is.True);
            Assert.That(hub.CaptureSection("custom.section"), Is.Not.Null);
            Assert.That(hub.Controls.Contains("custom.ctrl.clear"), Is.True);

            defaultBinding.Dispose();
            Assert.That(hub.CaptureSection("pooling.bullets"), Is.Null);
            Assert.That(hub.Controls.Contains("pooling.bullets.clear"), Is.False);
            Assert.That(hub.CaptureSection("custom.section"), Is.Not.Null);

            customBinding.Dispose();
            Assert.That(hub.CaptureSection("custom.section"), Is.Null);
            Assert.That(hub.Controls.Contains("custom.ctrl.clear"), Is.False);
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

            var hub = new DebugHub();
            using var bindingA = unboundedPool.BindDebug(hub, "unbounded");
            using var bindingB = boundedPool.BindDebug(hub, "bounded");

            var handle = boundedPool.Rent();
            var h2 = boundedPool.Rent();
            h2.Return();
            boundedPool.TrimExcess(0);

            var unboundedSnapshot = hub.CaptureSection("pooling.unbounded");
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

            var boundedSnapshot = hub.CaptureSection("pooling.bounded");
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
            var hub = new DebugHub();
            using var binding = pool.BindDebug(hub, "bullets");

            Assert.That(hub.Controls.TryGet("pooling.bullets.clear", out var control), Is.True);
            Assert.That(control, Is.InstanceOf<DebugButton>());
            var button = (DebugButton)control!;

            Assert.That(button.IsInteractable, Is.False);
            var notReadyResult = hub.Invoke("pooling.bullets.clear");
            Assert.That(notReadyResult.IsSuccess, Is.False);
            Assert.That(notReadyResult.Error, Is.EqualTo(DebugControlError.NotInteractable));

            pool.Prewarm(2);
            Assert.That(button.IsInteractable, Is.True);

            var clearResult = hub.Invoke("pooling.bullets.clear");
            Assert.That(clearResult.IsSuccess, Is.True);
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(button.IsInteractable, Is.False);

            pool.Prewarm(1);
            pool.Dispose();

            Assert.That(button.IsInteractable, Is.False);
            Assert.DoesNotThrow(() =>
            {
                var afterDisposeHub = hub.Invoke("pooling.bullets.clear");
                Assert.That(afterDisposeHub.IsSuccess, Is.False);
                Assert.That(afterDisposeHub.Error, Is.EqualTo(DebugControlError.NotInteractable));

                var afterDisposeDirect = button.Invoke();
                Assert.That(afterDisposeDirect.IsSuccess, Is.False);
                Assert.That(afterDisposeDirect.Error, Is.EqualTo(DebugControlError.NotInteractable));
            });

            var disposedSnapshot = hub.CaptureSection("pooling.bullets")!.Data!.Value;
            Assert.That(disposedSnapshot.GetProperty("isDisposed").GetBoolean(), Is.True);
        }
    }
}
