using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITYKITS_TWEEN_TIME
using UnityKits.Time;
#endif
#if UNITYKITS_TWEEN_UGUI
using UnityEngine.UI;
#endif
#if UNITYKITS_TWEEN_R3
using R3;
#endif
#if UNITYKITS_TWEEN_VCONTAINER
using VContainer;
#endif
#if UNITYKITS_TWEEN_DEBUG
using UnityKits.Debug;
using UnityKits.Tween.Debug;
#endif

namespace UnityKits.Tween.Unity.Tests.EditMode
{
    [TestFixture]
    public sealed class TweenUnityEditModeTests
    {
        [Test]
        public void TransformExtensions_InterpolateAndReplacePrevious()
        {
            var go = new GameObject("TweenTransformTest");
            try
            {
                using var runner = new TweenRunner();
                go.transform.localPosition = Vector3.zero;
                go.transform.localScale = Vector3.one;

                var h1 = go.transform.TweenLocalPosition(new Vector3(10f, 0f, 0f), 1f, runner).ReplacePrevious();
                runner.Tick(0.5f);
                Assert.That(go.transform.localPosition.x, Is.EqualTo(5f).Within(1e-3f));

                var h2 = go.transform.TweenLocalPosition(new Vector3(0f, 20f, 0f), 1f, runner).ReplacePrevious();
                Assert.That(h1.IsActive, Is.False);
                Assert.That(h2.IsActive, Is.True);

                runner.Tick(1.0f);
                Assert.That(go.transform.localPosition.y, Is.EqualTo(20f).Within(1e-3f));
                Assert.That(h2.IsActive, Is.False);

                go.transform.TweenLocalScale(Vector3.one * 2f, 0.5f, runner).SetEase(Ease.OutQuad);
                runner.Tick(0.5f);
                Assert.That(go.transform.localScale.x, Is.EqualTo(2f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ComponentExtensions_CanvasGroupAndRectTransform()
        {
            var go = new GameObject("TweenComponentTest", typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                using var runner = new TweenRunner();
                var rt = go.GetComponent<RectTransform>();
                var cg = go.GetComponent<CanvasGroup>();
                rt.anchoredPosition = Vector2.zero;
                cg.alpha = 1f;

                rt.TweenAnchoredPosition(new Vector2(100f, -50f), 1f, runner);
                cg.TweenAlpha(0f, 1f, runner);

                runner.Tick(0.5f);
                Assert.That(rt.anchoredPosition.x, Is.EqualTo(50f).Within(1e-3f));
                Assert.That(rt.anchoredPosition.y, Is.EqualTo(-25f).Within(1e-3f));
                Assert.That(cg.alpha, Is.EqualTo(0.5f).Within(1e-3f));

                runner.Tick(0.5f);
                Assert.That(cg.alpha, Is.EqualTo(0f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VisualElementExtensions_WriteStyleProperties()
        {
            using var runner = new TweenRunner();
            var ve = new VisualElement();

            ve.TweenOpacity(0.5f, 1f, runner).From(0f);
            ve.TweenTranslate(new Vector2(40f, 20f), 1f, runner).From(Vector2.zero);
            ve.TweenScale(new Vector2(2f, 2f), 1f, runner).From(Vector2.one);
            ve.TweenRotate(90f, 1f, runner).From(0f);
            ve.TweenBackgroundColor(Color.red, 1f, runner).From(Color.black);

            runner.Tick(0.5f);

            Assert.That(ve.style.opacity.value, Is.EqualTo(0.25f).Within(1e-3f));
            Assert.That(ve.style.translate.value.x.value, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(ve.style.translate.value.y.value, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(ve.style.scale.value.value.x, Is.EqualTo(1.5f).Within(1e-3f));
            Assert.That(ve.style.rotate.value.angle.ToDegrees(), Is.EqualTo(45f).Within(1e-2f));
            Assert.That(ve.style.backgroundColor.value.r, Is.EqualTo(0.5f).Within(1e-3f));
        }

        [Test]
        public void AnimationCurveEase_EvaluatesCurve()
        {
            using var runner = new TweenRunner();
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            var value = 0f;

            runner.To(0f, 100f, 1f, v => value = v).SetEase(curve);
            runner.Tick(0.25f);
            Assert.That(value, Is.EqualTo(25f).Within(1e-2f));
        }

        [Test]
        public void DestroyedTarget_AutoCancelsSilently()
        {
            var go = new GameObject("TweenDestroyTest");
            using var runner = new TweenRunner();
            var cancelCalled = false;
            var handle = go.transform.TweenLocalScale(Vector3.one * 3f, 1f, runner).OnCancel(() => cancelCalled = true);

            UnityEngine.Object.DestroyImmediate(go);
            Assert.DoesNotThrow(() => runner.Tick(0.5f));
            Assert.That(handle.IsActive, Is.False);
            Assert.That(cancelCalled, Is.False);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }

#if UNITYKITS_TWEEN_TIME
        private sealed class TestChannelSet : ITimeChannelSet
        {
            private readonly RootChannel _root = new RootChannel();

            public TimeChannel Root => _root;

            public TimeChannel[] GetRootChannels() => new TimeChannel[] { _root };

            private sealed class RootChannel : TimeChannel
            {
                public RootChannel()
                    : base("Root", "Root", null) { }
            }
        }

        [Test]
        public void TimeAdapter_FollowsTimeChannelScaleAndPause()
        {
            var time = new Time<TestChannelSet>();
            using var runner = new TweenRunner();
            var value = 0f;

            runner.To(0f, 10f, 1f, v => value = v).WithTimeChannel(time.Channels.Root);

            time.Channels.Root.Scale = 0.5f;
            time.Tick(1f);
            runner.Tick(1f);
            Assert.That(value, Is.EqualTo(5f).Within(1e-3f));

            time.Channels.Root.Pause();
            time.Tick(1f);
            runner.Tick(1f);
            Assert.That(value, Is.EqualTo(5f).Within(1e-3f));
        }
#endif

#if UNITYKITS_TWEEN_UGUI
        [Test]
        public void UguiAdapter_TweensImageFillAmount()
        {
            var go = new GameObject("TweenUguiTest", typeof(UnityEngine.UI.Image));
            try
            {
                using var runner = new TweenRunner();
                var image = go.GetComponent<UnityEngine.UI.Image>();
                image.fillAmount = 0f;

                image.TweenFillAmount(1f, 1f, runner);
                runner.Tick(0.5f);
                Assert.That(image.fillAmount, Is.EqualTo(0.5f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
#endif

#if UNITYKITS_TWEEN_R3
        [Test]
        public void R3Adapter_AddToAndObserveCompleted()
        {
            using var runner = new TweenRunner();
            var completed = false;
            var h1 = runner.To(0f, 1f, 1f, _ => { });
            using (h1.ObserveCompleted().Subscribe(_ => completed = true))
            {
                runner.Tick(1f);
            }

            Assert.That(completed, Is.True);

            var bag = new DisposableBag();
            var h2 = runner.To(0f, 1f, 1f, _ => { }).AddTo(ref bag);
            Assert.That(h2.IsActive, Is.True);
            bag.Dispose();
            Assert.That(h2.IsActive, Is.False);
        }
#endif

#if UNITYKITS_TWEEN_VCONTAINER
        [Test]
        public void VContainerAdapter_DisposesRunnerOnScopeDispose()
        {
            var builder = new ContainerBuilder();
            builder.RegisterTweenRunner(Lifetime.Scoped);
            var container = builder.Build();
            var runner = container.Resolve<TweenRunner>();
            var handle = runner.To(0f, 1f, 1f, _ => { });

            Assert.That(handle.IsActive, Is.True);
            container.Dispose();
            Assert.That(runner.IsDisposed, Is.True);
            Assert.That(handle.IsActive, Is.False);
        }
#endif

#if UNITYKITS_TWEEN_DEBUG
        [Test]
        public void DebugAdapter_ReportsSnapshotAndCancelsAll()
        {
            using var runner = new TweenRunner();
            var hub = new DebugHub();
            using var binding = runner.BindDebug(hub);

            runner.To(0f, 1f, 1f, _ => { });
            var section = hub.CaptureSection("tween");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("activeCount").GetInt32(), Is.EqualTo(1));

            hub.Invoke("tween.cancelAll");
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }
#endif
    }
}
