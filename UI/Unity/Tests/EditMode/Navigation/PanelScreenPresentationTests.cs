#if UNITYKITS_UI_NAVIGATION
using System;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.Navigation;

namespace UnityKits.UI.Tests
{
    public sealed class PanelScreenPresentationTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("PanelScreenPresentationTestsHost");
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
            Assert.Throws<ArgumentNullException>(() => new PanelScreenPresentation((PanelRenderer)null!));
            Assert.Throws<ArgumentNullException>(() => new PanelScreenPresentation((VisualElement)null!));
            Assert.Throws<ArgumentNullException>(() => new PanelScreenPresentation((UIDocument)null!));
        }

        [Test]
        public void ShowAsync_RestoresDisplayAndClearsHiddenClassAndInputBlock()
        {
            var screen = new VisualElement();
            screen.style.display = DisplayStyle.None;
            _root!.Add(screen);

            using var presentation = new PanelScreenPresentation(screen);
            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(screen.ClassListContains(PanelScreenPresentation.HiddenClassName), Is.False);
            Assert.That(screen.AcceptsInput(), Is.True);
        }

        [Test]
        public void HideAsync_HideWithDisplayNoneTrue_HidesBlocksInputAndBlursFocus()
        {
            var screen = new VisualElement();
            var button = new Button { focusable = true };
            screen.Add(button);
            _root!.Add(screen);

            button.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(button));

            using var presentation = new PanelScreenPresentation(screen, hideWithDisplayNone: true);
            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(screen.ClassListContains(PanelScreenPresentation.HiddenClassName), Is.True);
            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(_root.focusController?.focusedElement, Is.Not.EqualTo(button));
        }

        [Test]
        public void HideAsync_HideWithDisplayNoneFalse_KeepsDisplayFlexAndBlocksInput()
        {
            var screen = new VisualElement();
            screen.style.display = DisplayStyle.Flex;
            _root!.Add(screen);

            using var presentation = new PanelScreenPresentation(screen, hideWithDisplayNone: false);
            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(screen.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(screen.ClassListContains(PanelScreenPresentation.HiddenClassName), Is.True);
            Assert.That(screen.AcceptsInput(), Is.False);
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

            using var presentation = new PanelScreenPresentation(screen);
            presentation.SetInputBlocked(true);
            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.That(button.AcceptsInput(), Is.False);
            Assert.That(scroll.AcceptsInput(), Is.False);

            presentation.SetInputBlocked(false);
            Assert.That(button.AcceptsInput(), Is.True);
            Assert.That(scroll.AcceptsInput(), Is.True);
        }
    }
}
#endif
