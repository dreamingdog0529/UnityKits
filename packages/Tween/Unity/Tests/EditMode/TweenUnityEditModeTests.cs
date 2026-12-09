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
        private static readonly int _testFloatAId = Shader.PropertyToID("_TestFloatA");
        private static readonly int _testFloatBId = Shader.PropertyToID("_TestFloatB");
        private static readonly int _testVec4Id = Shader.PropertyToID("_TestVec4");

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

        [Test]
        public void CompleteBeforeFirstTick_InitializesStartValueFromUnityTarget()
        {
            var go = new GameObject("TweenImmediateCompleteTest");
            try
            {
                using var runner = new TweenRunner();
                go.transform.localPosition = new Vector3(10f, 20f, 30f);

                // Yoyo 2 loops: ends back at StartValue (10,20,30), NOT Vector3.zero
                var h = go
                    .transform.TweenLocalPosition(new Vector3(50f, 60f, 70f), 1f, runner)
                    .SetLoops(2, LoopType.Yoyo);
                h.Complete();

                Assert.That(go.transform.localPosition.x, Is.EqualTo(10f).Within(1e-3f));
                Assert.That(go.transform.localPosition.y, Is.EqualTo(20f).Within(1e-3f));
                Assert.That(go.transform.localPosition.z, Is.EqualTo(30f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AxisShortcuts_DistinctAxesDoNotCollideOnReplacePrevious()
        {
            var goTransform = new GameObject("TweenAxisTransformTest");
            var goRect = new GameObject("TweenAxisRectTest", typeof(RectTransform));
            try
            {
                using var runner = new TweenRunner();
                goTransform.transform.localPosition = Vector3.zero;
                goTransform.transform.localScale = Vector3.one;
                var rt = goRect.GetComponent<RectTransform>();
                rt.anchoredPosition = Vector2.zero;

                var hx = goTransform.transform.TweenLocalPositionX(10f, 1f, runner).ReplacePrevious();
                var hy = goTransform.transform.TweenLocalPositionY(20f, 1f, runner).ReplacePrevious();
                var hz = goTransform.transform.TweenLocalPositionZ(30f, 1f, runner).ReplacePrevious();
                var sx = goTransform.transform.TweenLocalScaleX(3f, 1f, runner).ReplacePrevious();
                var sy = goTransform.transform.TweenLocalScaleY(5f, 1f, runner).ReplacePrevious();
                var sz = goTransform.transform.TweenLocalScaleZ(7f, 1f, runner).ReplacePrevious();
                var ax = rt.TweenAnchoredPositionX(30f, 1f, runner).ReplacePrevious();
                var ay = rt.TweenAnchoredPositionY(40f, 1f, runner).ReplacePrevious();

                Assert.That(hx.IsActive, Is.True);
                Assert.That(hy.IsActive, Is.True);
                Assert.That(hz.IsActive, Is.True);
                Assert.That(sx.IsActive, Is.True);
                Assert.That(sy.IsActive, Is.True);
                Assert.That(sz.IsActive, Is.True);
                Assert.That(ax.IsActive, Is.True);
                Assert.That(ay.IsActive, Is.True);

                runner.Tick(0.5f);
                Assert.That(goTransform.transform.localPosition.x, Is.EqualTo(5f).Within(1e-3f));
                Assert.That(goTransform.transform.localPosition.y, Is.EqualTo(10f).Within(1e-3f));
                Assert.That(goTransform.transform.localPosition.z, Is.EqualTo(15f).Within(1e-3f));
                Assert.That(goTransform.transform.localScale.x, Is.EqualTo(2f).Within(1e-3f));
                Assert.That(goTransform.transform.localScale.y, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(goTransform.transform.localScale.z, Is.EqualTo(4f).Within(1e-3f));
                Assert.That(rt.anchoredPosition.x, Is.EqualTo(15f).Within(1e-3f));
                Assert.That(rt.anchoredPosition.y, Is.EqualTo(20f).Within(1e-3f));

                // World PositionZ also interpolates independently
                var goWorld = new GameObject("TweenWorldZTest");
                try
                {
                    goWorld.transform.position = Vector3.zero;
                    var wx = goWorld.transform.TweenPositionX(4f, 1f, runner).ReplacePrevious();
                    var wz = goWorld.transform.TweenPositionZ(8f, 1f, runner).ReplacePrevious();
                    Assert.That(wx.IsActive, Is.True);
                    Assert.That(wz.IsActive, Is.True);
                    runner.Tick(0.5f);
                    Assert.That(goWorld.transform.position.x, Is.EqualTo(2f).Within(1e-3f));
                    Assert.That(goWorld.transform.position.z, Is.EqualTo(4f).Within(1e-3f));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(goWorld);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goTransform);
                UnityEngine.Object.DestroyImmediate(goRect);
            }
        }

        [Test]
        public void MaterialExtensions_DistinctPropertiesAndVector4WComponent()
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Hidden/InternalErrorShader");
            }

            Assert.That(shader, Is.Not.Null);
            var mat = new Material(shader);
            try
            {
                using var runner = new TweenRunner();
                mat.SetFloat(_testFloatAId, 0f);
                mat.SetFloat(_testFloatBId, 10f);
                mat.SetVector(_testVec4Id, new Vector4(1f, 2f, 3f, 4f));

                var ha = mat.TweenFloat(_testFloatAId, 1f, 1f, runner).ReplacePrevious();
                var hb = mat.TweenFloat(_testFloatBId, 20f, 1f, runner).ReplacePrevious();
                var hv = mat.TweenVector(_testVec4Id, new Vector4(5f, 6f, 7f, 8f), 1f, runner).ReplacePrevious();

                // Distinct shader properties must not cancel each other
                Assert.That(ha.IsActive, Is.True);
                Assert.That(hb.IsActive, Is.True);
                Assert.That(hv.IsActive, Is.True);

                runner.Tick(0.5f);
                Assert.That(mat.GetFloat(_testFloatAId), Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(mat.GetFloat(_testFloatBId), Is.EqualTo(15f).Within(1e-3f));
                var v = mat.GetVector(_testVec4Id);
                Assert.That(v.x, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(v.y, Is.EqualTo(4f).Within(1e-3f));
                Assert.That(v.z, Is.EqualTo(5f).Within(1e-3f));
                Assert.That(v.w, Is.EqualTo(6f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void ComponentExtensions_SpriteRenderer_Camera_Light_AudioSource()
        {
            var go = new GameObject(
                "TweenMultiComponentTest",
                typeof(SpriteRenderer),
                typeof(Camera),
                typeof(Light),
                typeof(AudioSource)
            );
            try
            {
                using var runner = new TweenRunner();
                var sr = go.GetComponent<SpriteRenderer>();
                var cam = go.GetComponent<Camera>();
                var light = go.GetComponent<Light>();
                var audio = go.GetComponent<AudioSource>();

                sr.color = new Color(0f, 0f, 0f, 1f);
                cam.fieldOfView = 60f;
                cam.orthographicSize = 5f;
                cam.backgroundColor = Color.black;
                light.intensity = 1f;
                light.color = Color.black;
                audio.volume = 0f;
                audio.pitch = 1f;

                sr.TweenAlpha(0f, 1f, runner);
                cam.TweenFieldOfView(90f, 1f, runner);
                cam.TweenOrthographicSize(10f, 1f, runner);
                cam.TweenBackgroundColor(Color.white, 1f, runner);
                light.TweenIntensity(3f, 1f, runner);
                light.TweenColor(Color.red, 1f, runner);
                audio.TweenVolume(1f, 1f, runner);
                audio.TweenPitch(2f, 1f, runner);

                runner.Tick(0.5f);

                Assert.That(sr.color.a, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(cam.fieldOfView, Is.EqualTo(75f).Within(1e-3f));
                Assert.That(cam.orthographicSize, Is.EqualTo(7.5f).Within(1e-3f));
                Assert.That(cam.backgroundColor.r, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(light.intensity, Is.EqualTo(2f).Within(1e-3f));
                Assert.That(light.color.r, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(audio.volume, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(audio.pitch, Is.EqualTo(1.5f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VisualElementExtensions_SameFrameTranslateXY_PreserveBothAxes()
        {
            using var runner = new TweenRunner();
            var ve = new VisualElement();

            var hx = ve.TweenTranslateX(100f, 1f, runner).From(0f).ReplacePrevious();
            var hy = ve.TweenTranslateY(200f, 1f, runner).From(0f).ReplacePrevious();

            Assert.That(hx.IsActive, Is.True);
            Assert.That(hy.IsActive, Is.True);

            runner.Tick(0.5f);

            Assert.That(ve.style.translate.value.x.value, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(ve.style.translate.value.y.value, Is.EqualTo(100f).Within(1e-3f));
        }

        [Test]
        public void VisualElementExtensions_LayoutBorderScaleAndFontSize_WorkCorrectly()
        {
            using var runner = new TweenRunner();
            var ve = new VisualElement();
            ve.style.width = 100f;
            ve.style.height = 50f;
            ve.style.left = 0f;
            ve.style.top = 10f;
            ve.style.right = 0f;
            ve.style.bottom = 0f;
            ve.style.marginTop = 0f;
            ve.style.marginBottom = 0f;
            ve.style.marginLeft = 0f;
            ve.style.marginRight = 0f;
            ve.style.paddingTop = 0f;
            ve.style.paddingBottom = 0f;
            ve.style.paddingLeft = 0f;
            ve.style.paddingRight = 0f;
            ve.style.borderTopLeftRadius = 0f;
            ve.style.borderTopWidth = 2f;
            ve.style.borderTopColor = Color.black;
            ve.style.fontSize = 12f;

            var hsx = ve.TweenScaleX(3f, 1f, runner).From(1f).ReplacePrevious();
            var hsy = ve.TweenScaleY(5f, 1f, runner).From(1f).ReplacePrevious();
            Assert.That(hsx.IsActive, Is.True);
            Assert.That(hsy.IsActive, Is.True);

            ve.TweenWidth(200f, 1f, runner);
            ve.TweenHeight(150f, 1f, runner);
            ve.TweenLeft(20f, 1f, runner);
            ve.TweenTop(30f, 1f, runner);
            ve.TweenRight(40f, 1f, runner);
            ve.TweenBottom(50f, 1f, runner);
            ve.TweenMarginTop(10f, 1f, runner);
            ve.TweenMarginBottom(20f, 1f, runner);
            ve.TweenMarginLeft(30f, 1f, runner);
            ve.TweenMarginRight(40f, 1f, runner);
            ve.TweenPaddingTop(4f, 1f, runner);
            ve.TweenPaddingBottom(8f, 1f, runner);
            ve.TweenPaddingLeft(12f, 1f, runner);
            ve.TweenPaddingRight(16f, 1f, runner);
            ve.TweenBorderRadius(10f, 1f, runner);
            ve.TweenBorderWidth(6f, 1f, runner);
            ve.TweenBorderColor(Color.red, 1f, runner);
            ve.TweenFontSize(24f, 1f, runner);

            runner.Tick(0.5f);

            Assert.That(ve.style.scale.value.value.x, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(ve.style.scale.value.value.y, Is.EqualTo(3f).Within(1e-3f));
            Assert.That(ve.style.width.value.value, Is.EqualTo(150f).Within(1e-3f));
            Assert.That(ve.style.height.value.value, Is.EqualTo(100f).Within(1e-3f));
            Assert.That(ve.style.left.value.value, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(ve.style.top.value.value, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(ve.style.right.value.value, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(ve.style.bottom.value.value, Is.EqualTo(25f).Within(1e-3f));
            Assert.That(ve.style.marginTop.value.value, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(ve.style.marginBottom.value.value, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(ve.style.marginLeft.value.value, Is.EqualTo(15f).Within(1e-3f));
            Assert.That(ve.style.marginRight.value.value, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(ve.style.paddingTop.value.value, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(ve.style.paddingBottom.value.value, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(ve.style.paddingLeft.value.value, Is.EqualTo(6f).Within(1e-3f));
            Assert.That(ve.style.paddingRight.value.value, Is.EqualTo(8f).Within(1e-3f));
            Assert.That(ve.style.borderTopLeftRadius.value.value, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(ve.style.borderBottomRightRadius.value.value, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(ve.style.borderTopWidth.value, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(ve.style.borderBottomWidth.value, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(ve.style.borderTopColor.value.r, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(ve.style.borderRightColor.value.r, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(ve.style.fontSize.value.value, Is.EqualTo(18f).Within(1e-3f));

            // TweenSize updates width and height together
            var veSize = new VisualElement();
            veSize.style.width = 10f;
            veSize.style.height = 20f;
            veSize.TweenSize(new Vector2(110f, 220f), 1f, runner);
            runner.Tick(0.5f);
            Assert.That(veSize.style.width.value.value, Is.EqualTo(60f).Within(1e-3f));
            Assert.That(veSize.style.height.value.value, Is.EqualTo(120f).Within(1e-3f));
        }

        [Test]
        public void AnimationCurveEase_NonLinearCurveEvaluatesCorrectly()
        {
            using var runner = new TweenRunner();
            var curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 0.8f), new Keyframe(1f, 1f));
            var value = 0f;

            runner.To(0f, 100f, 1f, v => value = v).SetEase(curve);
            runner.Tick(0.5f);
            Assert.That(value, Is.EqualTo(80f).Within(1e-2f));
        }

#if UNITYKITS_TWEEN_UGUI
        [Test]
        public void UguiAdapter_LazyStartValue_ReadsUpdatedValueInSequence()
        {
            var go = new GameObject("TweenUguiLazyTest", typeof(UnityEngine.UI.Image));
            try
            {
                using var runner = new TweenRunner();
                var image = go.GetComponent<UnityEngine.UI.Image>();
                image.fillAmount = 0f;

                runner
                    .Sequence()
                    .Append(image.TweenFillAmount(0.6f, 0.5f, runner))
                    .Append(image.TweenFillAmount(1.0f, 1.0f, runner))
                    .Play();

                runner.Tick(0.5f);
                Assert.That(image.fillAmount, Is.EqualTo(0.6f).Within(1e-3f));

                // Halfway through second tween (0.6 -> 1.0) should be 0.8, NOT 0.5
                runner.Tick(0.5f);
                Assert.That(image.fillAmount, Is.EqualTo(0.8f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
#endif
    }
}
