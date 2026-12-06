using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class UiGroupTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiGroupTestsHost");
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
            Assert.Throws<ArgumentNullException>(() => new UiGroup(null!));
        }

        [Test]
        public void Alpha_ClampsToZeroOneRange()
        {
            var container = new VisualElement();
            _root!.Add(container);
            using var group = new UiGroup(container);

            group.Alpha = -0.5f;
            Assert.That(group.Alpha, Is.EqualTo(0f));

            group.Alpha = 1.5f;
            Assert.That(group.Alpha, Is.EqualTo(1f));

            group.Alpha = 0.4f;
            Assert.That(group.Alpha, Is.EqualTo(0.4f).Within(0.001f));
        }

        [Test]
        public void Interactable_PropagatesToDescendants_AndBlursFocus()
        {
            var container = new VisualElement();
            var button = new Button { focusable = true };
            container.Add(button);
            _root!.Add(container);

            using var group = new UiGroup(container);
            button.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(button));

            group.Interactable = false;
            Assert.That(button.enabledInHierarchy, Is.False);
            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(_root.focusController?.focusedElement, Is.Not.EqualTo(button));

            group.Interactable = true;
            Assert.That(button.enabledInHierarchy, Is.True);
            Assert.That(button.AcceptsInput(), Is.True);
        }

        [Test]
        public void IsInputBlocked_SavesAndRestoresPickingMode_AndBlocksEvents()
        {
            var container = new VisualElement { pickingMode = PickingMode.Position };
            var button = new Button { focusable = true };
            container.Add(button);
            _root!.Add(container);

            var clicked = 0;
            button.clicked += () => clicked++;

            using var group = new UiGroup(container);
            button.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(button));

            group.IsInputBlocked = true;
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(button.IsInputBlockedInHierarchy(), Is.True);
            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(_root.focusController?.focusedElement, Is.Not.EqualTo(button));

            using (var evt = NavigationSubmitEvent.GetPooled())
            {
                evt.target = button;
                button.SendEvent(evt);
            }

            Assert.That(clicked, Is.EqualTo(0));

            group.IsInputBlocked = false;
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Position));
            Assert.That(button.IsInputBlockedInHierarchy(), Is.False);
            Assert.That(button.AcceptsInput(), Is.True);

            using (var evt = NavigationSubmitEvent.GetPooled())
            {
                evt.target = button;
                button.SendEvent(evt);
            }

            Assert.That(clicked, Is.EqualTo(1));
        }

        [Test]
        public void Dispose_RestoresInputBlockedState()
        {
            var container = new VisualElement { pickingMode = PickingMode.Position };
            _root!.Add(container);

            var group = new UiGroup(container);
            group.IsInputBlocked = true;
            Assert.That(container.IsInputBlockedInHierarchy(), Is.True);

            group.Dispose();
            Assert.That(container.IsInputBlockedInHierarchy(), Is.False);
            Assert.That(container.pickingMode, Is.EqualTo(PickingMode.Position));
        }
    }
}
