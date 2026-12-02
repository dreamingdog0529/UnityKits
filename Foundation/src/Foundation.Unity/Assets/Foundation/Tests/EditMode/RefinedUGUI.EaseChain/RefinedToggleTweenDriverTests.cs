using System.Collections.Generic;
using EaseChain;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace RefinedUGUI.Tests
{
    public class RefinedToggleTweenDriverTests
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
        public void Enable_SnapsToOffPose()
        {
            var rig = CreateRig();
            rig.RectTransform.anchoredPosition = new Vector2(99f, 99f);
            rig.Image.color = Color.red;

            rig.Driver.InvokeOnEnable();

            Assert.AreEqual(Vector2.zero, rig.RectTransform.anchoredPosition);
            Assert.AreEqual(Color.white, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void Enable_WhenAlreadyOn_SnapsToOnPose()
        {
            var rig = CreateRig();
            rig.Toggle.IsOn = true;

            rig.Driver.InvokeOnEnable();

            Assert.AreEqual(new Vector2(40f, 0f), rig.RectTransform.anchoredPosition);
            Assert.AreEqual(Color.green, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void ToggleOn_TweensKnobPositionAndColor()
        {
            var rig = CreateRig();
            rig.Driver.InvokeOnEnable();

            rig.Toggle.IsOn = true;

            TweenEngine.Update(0.5f);
            Assert.That(rig.RectTransform.anchoredPosition.x, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(rig.Image.color.g, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(rig.Image.color.r, Is.EqualTo(0.5f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.AreEqual(new Vector2(40f, 0f), rig.RectTransform.anchoredPosition);
            Assert.AreEqual(Color.green, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void Retarget_MidTween_StartsFromCurrentValueWithoutCompetingTweens()
        {
            var rig = CreateRig();
            rig.Driver.InvokeOnEnable();

            rig.Toggle.IsOn = true;
            TweenEngine.Update(0.5f);
            Assert.That(rig.RectTransform.anchoredPosition.x, Is.EqualTo(20f).Within(1e-4f));

            rig.Toggle.IsOn = false;
            Assert.AreEqual(2, TweenEngine.ActiveCount);

            TweenEngine.Update(0.5f);
            Assert.That(rig.RectTransform.anchoredPosition.x, Is.EqualTo(10f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.AreEqual(Vector2.zero, rig.RectTransform.anchoredPosition);
            Assert.AreEqual(Color.white, rig.Image.color);
        }

        [Test]
        public void Disable_MidTween_CancelsAndFreezesValues()
        {
            var rig = CreateRig();
            rig.Driver.InvokeOnEnable();

            rig.Toggle.IsOn = true;
            TweenEngine.Update(0.25f);
            var frozen = rig.RectTransform.anchoredPosition;

            rig.Driver.InvokeOnDisable();
            Assert.AreEqual(0, TweenEngine.ActiveCount);

            TweenEngine.Update(1f);
            Assert.AreEqual(frozen, rig.RectTransform.anchoredPosition);
        }

        [Test]
        public void Destroy_CancelsTweens()
        {
            var rig = CreateRig();
            rig.Driver.InvokeOnEnable();

            rig.Toggle.IsOn = true;
            Assert.Greater(TweenEngine.ActiveCount, 0);

            rig.Driver.InvokeOnDestroy();

            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        [Test]
        public void ZeroDuration_SnapsOnToggle()
        {
            var rig = CreateRig();
            rig.Driver.Duration = 0f;
            rig.Driver.InvokeOnEnable();

            rig.Toggle.IsOn = true;

            Assert.AreEqual(new Vector2(40f, 0f), rig.RectTransform.anchoredPosition);
            Assert.AreEqual(Color.green, rig.Image.color);
            Assert.AreEqual(0, TweenEngine.ActiveCount);
        }

        private Rig CreateRig()
        {
            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            var rectTransform = gameObject.AddComponent<RectTransform>();
            var image = gameObject.AddComponent<Image>();
            var toggle = gameObject.AddComponent<RefinedToggle>();
            var driver = gameObject.AddComponent<TestRefinedToggleTweenDriver>();
            driver.Toggle = toggle;
            driver.TargetGraphic = image;
            driver.TargetTransform = rectTransform;
            driver.OffColor = Color.white;
            driver.OnColor = Color.green;
            driver.OffAnchoredPosition = Vector2.zero;
            driver.OnAnchoredPosition = new Vector2(40f, 0f);
            driver.Duration = 1f;
            driver.Ease = Ease.Linear;
            return new Rig(toggle, image, rectTransform, driver);
        }

        private sealed class TestRefinedToggleTweenDriver : RefinedToggleTweenDriver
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
            public Rig(RefinedToggle toggle, Image image, RectTransform rectTransform, TestRefinedToggleTweenDriver driver)
            {
                Toggle = toggle;
                Image = image;
                RectTransform = rectTransform;
                Driver = driver;
            }

            public RefinedToggle Toggle { get; }

            public Image Image { get; }

            public RectTransform RectTransform { get; }

            public TestRefinedToggleTweenDriver Driver { get; }
        }
    }
}
