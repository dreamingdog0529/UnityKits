using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class UiInputBlockerTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiInputBlockerTestsHost");
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _root = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            _root = null;
        }

        [Test]
        public void Constructor_NullRoot_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new UiInputBlocker(null!));
        }

        [Test]
        public void IsBlocked_SavesAndRestoresPickingMode_AddsSemanticClass_AndBlocksEvents()
        {
            var container = new VisualElement { pickingMode = PickingMode.Position };
            var button = new Button { focusable = true };
            container.Add(button);
            _root!.Add(container);

            var clicked = 0;
            button.clicked += () => clicked++;

            using var blocker = new UiInputBlocker(container);
            button.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(button));

            blocker.IsBlocked = true;
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(container.ClassListContains(UiVisualElementExtensions.InputBlockedClassName), Is.True);
            Assert.That(UiVisualElementExtensions.InputBlockedClassName, Is.EqualTo("uk-input-blocked"));
            Assert.That(button.IsInputBlockedInHierarchy(), Is.True);
            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(blocker.AcceptsInput, Is.False);
            Assert.That(_root.focusController?.focusedElement, Is.Not.EqualTo(button));

            using (var evt = NavigationSubmitEvent.GetPooled())
            {
                evt.target = button;
                button.SendEvent(evt);
            }

            Assert.That(clicked, Is.EqualTo(0));

            blocker.IsBlocked = false;
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Position));
            Assert.That(container.ClassListContains(UiVisualElementExtensions.InputBlockedClassName), Is.False);
            Assert.That(button.IsInputBlockedInHierarchy(), Is.False);
            Assert.That(button.AcceptsInput(), Is.True);
            Assert.That(blocker.AcceptsInput, Is.True);

            using (var evt = NavigationSubmitEvent.GetPooled())
            {
                evt.target = button;
                button.SendEvent(evt);
            }

            Assert.That(clicked, Is.EqualTo(1));
        }

        [Test]
        public void Dispose_RestoresInputBlockedState_AndThrowsIfReblocked()
        {
            var container = new VisualElement { pickingMode = PickingMode.Position };
            _root!.Add(container);

            var blocker = new UiInputBlocker(container);
            blocker.IsBlocked = true;
            Assert.That(container.IsInputBlockedInHierarchy(), Is.True);

            blocker.Dispose();
            Assert.That(container.IsInputBlockedInHierarchy(), Is.False);
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Position));
            Assert.Throws<ObjectDisposedException>(() => blocker.IsBlocked = true);
        }
    }
}
