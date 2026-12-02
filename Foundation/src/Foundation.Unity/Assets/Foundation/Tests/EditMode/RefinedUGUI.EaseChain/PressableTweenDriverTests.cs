using System.Collections.Generic;
using EaseChain;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RefinedUGUI.Tests
{
    public class PressableTweenDriverTests
    {
        private readonly List<GameObject> _roots = new();

        [SetUp]
        public void SetUp()
        {
            TweenEngine.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.DestroyImmediate(root);
            }

            _roots.Clear();
            TweenEngine.Clear();
        }

        [Test]
        public void Enable_SnapsToNormalTargetsWithoutTweens()
        {
            var rig = CreateRig();
            rig.Image.color = Color.red;
            rig.Driver.Normal = Settings(Color.green);
            rig.Driver.Highlighted = Settings(Color.black);

            rig.Driver.InvokeOnEnable();

            Assert.AreEqual(PressableVisualStateKind.Normal, rig.Driver.CurrentState);
            Assert.AreEqual(Color.green, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void Enter_TweensColorToHighlighted()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            Assert.AreEqual(PressableVisualStateKind.Highlighted, rig.Driver.CurrentState);

            TweenEngine.Update(0.5f);
            Assert.That(rig.Image.color.r, Is.EqualTo(0.5f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.AreEqual(Color.black, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void PressAndRelease_CyclesThroughPressedAndHighlighted()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.Pressed = Settings(Color.red);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            Down(rig.Button);
            Assert.AreEqual(PressableVisualStateKind.Pressed, rig.Driver.CurrentState);
            TweenEngine.Update(1f);
            Assert.AreEqual(Color.red, rig.Image.color);

            Up(rig.Button);
            Assert.AreEqual(PressableVisualStateKind.Highlighted, rig.Driver.CurrentState);
            TweenEngine.Update(1f);
            Assert.AreEqual(Color.black, rig.Image.color);

            Exit(rig.Button);
            Assert.AreEqual(PressableVisualStateKind.Normal, rig.Driver.CurrentState);
            TweenEngine.Update(1f);
            Assert.AreEqual(Color.white, rig.Image.color);
        }

        [Test]
        public void Focus_SelectHighlightsAndDeselectReturnsToNormal()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.InvokeOnEnable();

            ((ISelectHandler)rig.Button).OnSelect(new BaseEventData(null));
            Assert.AreEqual(PressableVisualStateKind.Highlighted, rig.Driver.CurrentState);
            TweenEngine.Update(1f);
            Assert.AreEqual(Color.black, rig.Image.color);

            ((IDeselectHandler)rig.Button).OnDeselect(new BaseEventData(null));
            Assert.AreEqual(PressableVisualStateKind.Normal, rig.Driver.CurrentState);
            TweenEngine.Update(1f);
            Assert.AreEqual(Color.white, rig.Image.color);
        }

        [Test]
        public void InteractableOff_MidTween_RetargetsToDisabledWithoutCompetingTweens()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.Disabled = Settings(Color.blue);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            TweenEngine.Update(0.5f);

            rig.Button.IsInteractable = false;

            Assert.AreEqual(PressableVisualStateKind.Disabled, rig.Driver.CurrentState);
            Assert.AreEqual(3, TweenEngine.ActiveCount);

            TweenEngine.Update(1f);
            Assert.AreEqual(Color.blue, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void Retarget_MidAnimation_StartsFromCurrentValue()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.Pressed = Settings(Color.red);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            TweenEngine.Update(0.5f);
            Assert.That(rig.Image.color.r, Is.EqualTo(0.5f).Within(1e-4f));

            Down(rig.Button);
            Assert.AreEqual(3, TweenEngine.ActiveCount);

            TweenEngine.Update(0.5f);
            Assert.That(rig.Image.color.r, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(rig.Image.color.g, Is.EqualTo(0.25f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.AreEqual(Color.red, rig.Image.color);
        }

        [Test]
        public void Disable_MidTween_CancelsAndFreezesValues()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            TweenEngine.Update(0.25f);
            var frozen = rig.Image.color;

            rig.Driver.InvokeOnDisable();
            Assert.AreEqual(0, TweenEngine.ActiveCount);

            TweenEngine.Update(1f);
            Assert.AreEqual(frozen, rig.Image.color);
        }

        [Test]
        public void Destroy_CancelsTweens()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            Assert.Greater(TweenEngine.ActiveCount, 0);

            rig.Driver.InvokeOnDestroy();

            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void ScaleAndPosition_ReachStateTargetsFromCapturedBasePose()
        {
            var rig = CreateRig();
            rig.RectTransform.anchoredPosition = new Vector2(5f, 5f);
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.white, scale: 2f, offset: new Vector2(10f, 20f));
            rig.Driver.InvokeOnEnable();

            Assert.AreEqual(Vector3.one, rig.RectTransform.localScale);
            Assert.AreEqual(new Vector2(5f, 5f), rig.RectTransform.anchoredPosition);

            Enter(rig.Button);
            TweenEngine.Update(1f);

            Assert.AreEqual(new Vector3(2f, 2f, 2f), rig.RectTransform.localScale);
            Assert.AreEqual(new Vector2(15f, 25f), rig.RectTransform.anchoredPosition);
        }

        [Test]
        public void ZeroDuration_SnapsOnStateChange()
        {
            var rig = CreateRig();
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black, duration: 0f);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);

            Assert.AreEqual(Color.black, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void NoTargetGraphic_StillAnimatesTransformAndState()
        {
            var rig = CreateRig();
            rig.Driver.TargetGraphic = null;
            rig.Driver.Normal = Settings(Color.white);
            rig.Driver.Highlighted = Settings(Color.black, scale: 3f);
            rig.Driver.InvokeOnEnable();

            Enter(rig.Button);
            TweenEngine.Update(1f);

            Assert.AreEqual(PressableVisualStateKind.Highlighted, rig.Driver.CurrentState);
            Assert.AreEqual(new Vector3(3f, 3f, 3f), rig.RectTransform.localScale);
        }

        private static PressableVisualStateSettings Settings(Color color, float scale = 1f, Vector2 offset = default, float duration = 1f)
        {
            return new PressableVisualStateSettings
            {
                Color = color,
                Scale = scale,
                AnchoredPositionOffset = offset,
                Duration = duration,
                Ease = Ease.Linear,
            };
        }

        private static void Enter(Pressable pressable)
        {
            ((IPointerEnterHandler)pressable).OnPointerEnter(new PointerEventData(null));
        }

        private static void Exit(Pressable pressable)
        {
            ((IPointerExitHandler)pressable).OnPointerExit(new PointerEventData(null));
        }

        private static void Down(Pressable pressable)
        {
            ((IPointerDownHandler)pressable).OnPointerDown(new PointerEventData(null));
        }

        private static void Up(Pressable pressable)
        {
            ((IPointerUpHandler)pressable).OnPointerUp(new PointerEventData(null));
        }

        private Rig CreateRig()
        {
            var gameObject = new GameObject("Button");
            _roots.Add(gameObject);
            var rectTransform = gameObject.AddComponent<RectTransform>();
            var image = gameObject.AddComponent<Image>();
            var button = gameObject.AddComponent<RefinedButton>();
            var driver = gameObject.AddComponent<TestPressableTweenDriver>();
            driver.Pressable = button;
            driver.TargetGraphic = image;
            driver.TargetTransform = rectTransform;
            return new Rig(gameObject, button, image, rectTransform, driver);
        }

        private sealed class TestPressableTweenDriver : PressableTweenDriver
        {
            public void InvokeOnEnable()
            {
                OnEnable();
            }

            public void InvokeOnDisable()
            {
                OnDisable();
            }

            public void InvokeOnDestroy()
            {
                OnDestroy();
            }
        }

        private sealed class Rig
        {
            public Rig(GameObject root, RefinedButton button, Image image, RectTransform rectTransform, TestPressableTweenDriver driver)
            {
                Root = root;
                Button = button;
                Image = image;
                RectTransform = rectTransform;
                Driver = driver;
            }

            public GameObject Root { get; }

            public RefinedButton Button { get; }

            public Image Image { get; }

            public RectTransform RectTransform { get; }

            public TestPressableTweenDriver Driver { get; }
        }
    }
}
