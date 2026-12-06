#if UNITYKITS_UI_NAVIGATION
using System;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.Navigation;

namespace UnityKits.UI.Tests
{
    public sealed class VisualElementScreenPresentationTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("VisualElementScreenPresentationTestsHost");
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
        public void Constructor_NullArguments_ThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new VisualElementScreenPresentation((VisualElement)null!));
            Assert.Throws<ArgumentNullException>(() => new VisualElementScreenPresentation((UIDocument)null!));
            Assert.Throws<ArgumentNullException>(() => new VisualElementScreenPresentation((UiGroup)null!));
        }

        [Test]
        public void ShowAsync_RestoresDisplayAlphaInteractableAndInput()
        {
            var screen = new VisualElement();
            screen.style.display = DisplayStyle.None;
            screen.style.opacity = 0f;
            screen.SetEnabled(false);
            _root!.Add(screen);

            using var presentation = new VisualElementScreenPresentation(screen);
            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(presentation.Group.Alpha, Is.EqualTo(1f));
            Assert.That(presentation.Group.Interactable, Is.True);
            Assert.That(presentation.Group.IsInputBlocked, Is.False);
            Assert.That(screen.AcceptsInput(), Is.True);
        }

        [Test]
        public void HideAsync_HideWithDisplayNoneTrue_HidesAndBlursFocus()
        {
            var screen = new VisualElement();
            var button = new Button { focusable = true };
            screen.Add(button);
            _root!.Add(screen);

            button.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(button));

            using var presentation = new VisualElementScreenPresentation(screen, hideWithDisplayNone: true);
            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(presentation.Group.Alpha, Is.EqualTo(0f));
            Assert.That(presentation.Group.Interactable, Is.False);
            Assert.That(presentation.Group.IsInputBlocked, Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.Not.EqualTo(button));
        }

        [Test]
        public void HideAsync_HideWithDisplayNoneFalse_KeepsDisplayFlex()
        {
            var screen = new VisualElement();
            screen.style.display = DisplayStyle.Flex;
            _root!.Add(screen);

            using var presentation = new VisualElementScreenPresentation(screen, hideWithDisplayNone: false);
            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(presentation.Group.Alpha, Is.EqualTo(0f));
            Assert.That(presentation.Group.Interactable, Is.False);
            Assert.That(presentation.Group.IsInputBlocked, Is.True);
        }

        [Test]
        public void SetInputBlocked_PropagatesToDescendants_AndPreservedAcrossShowAsync()
        {
            var screen = new VisualElement();
            var button = new Button();
            var scroll = new ScrollView();
            screen.Add(button);
            screen.Add(scroll);
            _root!.Add(screen);

            using var presentation = new VisualElementScreenPresentation(screen);
            presentation.SetInputBlocked(true);
            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(presentation.Group.Interactable, Is.True);
            Assert.That(presentation.Group.IsInputBlocked, Is.True);
            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(scroll.AcceptsInput(), Is.False);

            presentation.SetInputBlocked(false);
            Assert.That(presentation.Group.IsInputBlocked, Is.False);
            Assert.That(button.AcceptsInput(), Is.True);
            Assert.That(scroll.AcceptsInput(), Is.True);
        }
    }
}
#endif
