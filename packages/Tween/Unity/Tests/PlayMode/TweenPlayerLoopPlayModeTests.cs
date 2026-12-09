using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITYKITS_TWEEN_VCONTAINER
using VContainer;
#endif

namespace UnityKits.Tween.Unity.Tests.PlayMode
{
    [TestFixture]
    public sealed class TweenPlayerLoopPlayModeTests
    {
        [TearDown]
        public void TearDown()
        {
            Tween.CancelAll();
        }

        [UnityTest]
        public IEnumerator DefaultRunner_DrivesTransformViaPlayerLoop()
        {
            var go = new GameObject("PlayModeTweenTarget");
            try
            {
                go.transform.localScale = Vector3.one;
                var completed = false;
                var handle = go
                    .transform.TweenLocalScale(Vector3.one * 2f, 0.1f)
                    .SetEase(Ease.OutQuad)
                    .OnComplete(() => completed = true);

                var timeout = UnityEngine.Time.realtimeSinceStartup + 2f;
                while (handle.IsActive && UnityEngine.Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                }

                Assert.That(completed, Is.True);
                Assert.That(go.transform.localScale.x, Is.EqualTo(2f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator DestroyedGameObject_AutoCancelsInPlayMode()
        {
            var go = new GameObject("PlayModeDestroyTarget");
            var handle = go.transform.TweenLocalPosition(new Vector3(5f, 0f, 0f), 1f);
            Assert.That(handle.IsActive, Is.True);

            UnityEngine.Object.Destroy(go);
            yield return null;
            yield return null;

            Assert.That(handle.IsActive, Is.False);
        }

        [Test]
        public async Task ToAwaitable_CompletesViaPlayerLoop()
        {
            var go = new GameObject("PlayModeAwaitableTarget");
            try
            {
                var handle = go.transform.TweenLocalScale(Vector3.one * 1.5f, 0.05f);
                await handle.ToAwaitable();

                Assert.That(handle.IsActive, Is.False);
                Assert.That(go.transform.localScale.x, Is.EqualTo(1.5f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
            }
        }

        [Test]
        public async Task ToAwaitable_Cancellation_CancelsTweenAndThrows()
        {
            var go = new GameObject("PlayModeAwaitableCancelTarget");
            try
            {
                using var cts = new CancellationTokenSource();
                var handle = go.transform.TweenLocalScale(Vector3.one * 2f, 2f);
                var awaitable = handle.ToAwaitable(cts.Token);
                cts.Cancel();

                try
                {
                    await awaitable;
                    Assert.Fail("Expected OperationCanceledException.");
                }
                catch (OperationCanceledException)
                {
                    // Expected
                }

                Assert.That(handle.IsActive, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator LateUpdate_AndFixedUpdate_DriveTweensViaPlayerLoop()
        {
            var lateVal = 0f;
            var fixedVal = 0f;

            var lateHandle = Tween.To(0f, 10f, 0.05f, v => lateVal = v).SetUpdateTiming(TweenUpdateTiming.LateUpdate);
            var fixedHandle = Tween
                .To(0f, 10f, 0.05f, v => fixedVal = v)
                .SetUpdateTiming(TweenUpdateTiming.FixedUpdate);

            var timeout = UnityEngine.Time.realtimeSinceStartup + 2f;
            while ((lateHandle.IsActive || fixedHandle.IsActive) && UnityEngine.Time.realtimeSinceStartup < timeout)
            {
                yield return null;
            }

            Assert.That(lateHandle.IsActive, Is.False);
            Assert.That(fixedHandle.IsActive, Is.False);
            Assert.That(lateVal, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(fixedVal, Is.EqualTo(10f).Within(1e-3f));
        }

        [UnityTest]
        public IEnumerator UnscaledTimeMode_AdvancesWhenTimeScaleIsZero()
        {
            var prevScale = UnityEngine.Time.timeScale;
            UnityEngine.Time.timeScale = 0f;
            try
            {
                var unscaledVal = 0f;
                var scaledVal = 0f;

                var unscaled = Tween.To(0f, 10f, 0.05f, v => unscaledVal = v).SetTimeMode(TweenTimeMode.Unscaled);
                var scaled = Tween.To(0f, 10f, 0.05f, v => scaledVal = v).SetTimeMode(TweenTimeMode.Scaled);

                var timeout = UnityEngine.Time.realtimeSinceStartup + 2f;
                while (unscaled.IsActive && UnityEngine.Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                }

                Assert.That(unscaled.IsActive, Is.False);
                Assert.That(unscaledVal, Is.EqualTo(10f).Within(1e-3f));
                Assert.That(scaled.IsActive, Is.True);
                Assert.That(scaledVal, Is.EqualTo(0f).Within(1e-3f));
                scaled.Cancel();
            }
            finally
            {
                UnityEngine.Time.timeScale = prevScale;
            }
        }

#if UNITYKITS_TWEEN_VCONTAINER
        [UnityTest]
        public IEnumerator VContainerRunner_DrivesInPlayerLoopAndDetachesOnDispose()
        {
            var builder = new ContainerBuilder();
            builder.RegisterTweenRunner(Lifetime.Scoped);
            var container = builder.Build();
            var runner = container.Resolve<TweenRunner>();
            var val = 0f;

            var handle = runner.To(0f, 10f, 0.05f, v => val = v);
            var timeout = UnityEngine.Time.realtimeSinceStartup + 2f;
            while (handle.IsActive && UnityEngine.Time.realtimeSinceStartup < timeout)
            {
                yield return null;
            }

            Assert.That(val, Is.EqualTo(10f).Within(1e-3f));

            container.Dispose();
            Assert.That(runner.IsDisposed, Is.True);
            yield return null;
        }
#endif
    }
}
