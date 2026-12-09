using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.R3;

namespace UnityKits.UI.Tests
{
    public sealed class UiToolkitObservableExtensionsTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiToolkitObservableExtensionsTestsHost");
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
        public void ClickedAsObservable_FiresOnSubmit_AndCompletesOnDetach()
        {
            var button = new Button();
            _root!.Add(button);

            var count = 0;
            var completed = false;
            using var sub = button.ClickedAsObservable().Subscribe(_ => count++, _ => completed = true);

            SendSubmit(button);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(completed, Is.False);

            button.RemoveFromHierarchy();
            Assert.That(completed, Is.True);

            _root.Add(button);
            SendSubmit(button);
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ClickedAsObservable_BlockedByUiInputBlocker_DoesNotFire()
        {
            var container = new VisualElement();
            var button = new Button();
            container.Add(button);
            _root!.Add(container);

            using var blocker = new UiInputBlocker(container);
            var count = 0;
            using var sub = button.ClickedAsObservable().Subscribe(_ => count++);

            blocker.IsBlocked = true;
            SendSubmit(button);
            Assert.That(count, Is.EqualTo(0));

            blocker.IsBlocked = false;
            SendSubmit(button);
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void OnValueChangedAsObservable_EmitsNewValues_AndCompletesOnDetach()
        {
            var slider = new Slider(0f, 10f);
            _root!.Add(slider);

            var values = new List<float>();
            var completed = false;
            using var sub = slider.OnValueChangedAsObservable().Subscribe(v => values.Add(v), _ => completed = true);

            slider.value = 3.5f;
            slider.value = 8f;
            Assert.That(values, Is.EqualTo(new[] { 3.5f, 8f }));
            Assert.That(completed, Is.False);

            slider.RemoveFromHierarchy();
            Assert.That(completed, Is.True);
        }

        [Test]
        public void CancelledAsObservable_FiresOnNavigationCancel_AndRespectsInputBlock()
        {
            var container = new VisualElement();
            var element = new VisualElement { focusable = true };
            container.Add(element);
            _root!.Add(container);

            using var blocker = new UiInputBlocker(container);
            var count = 0;
            var completed = false;
            using var sub = element.CancelledAsObservable().Subscribe(_ => count++, _ => completed = true);

            SendCancel(element);
            Assert.That(count, Is.EqualTo(1));

            blocker.IsBlocked = true;
            SendCancel(element);
            Assert.That(count, Is.EqualTo(1));

            element.RemoveFromHierarchy();
            Assert.That(completed, Is.True);
        }

        [Test]
        public void HoverAndFocusObservables_EmitTransitions_AndResetOnDetach()
        {
            var element = new VisualElement { focusable = true };
            _root!.Add(element);

            var hoverStates = new List<bool>();
            var hoverCompleted = false;
            using var hoverSub = element
                .HoverStateAsObservable()
                .Subscribe(v => hoverStates.Add(v), _ => hoverCompleted = true);

            using (var enter = PointerEnterEvent.GetPooled())
            {
                enter.target = element;
                element.SendEvent(enter);
            }

            using (var leave = PointerLeaveEvent.GetPooled())
            {
                leave.target = element;
                element.SendEvent(leave);
            }

            element.RemoveFromHierarchy();
            Assert.That(hoverStates, Is.EqualTo(new[] { true, false, false }));
            Assert.That(hoverCompleted, Is.True);
        }

        [Test]
        public void BindTo_SyncsInitialAndSubsequentValues()
        {
            var toggle = new Toggle();
            using var prop = new ReactiveProperty<bool>(true);

            using var binding = toggle.BindTo(prop);
            Assert.That(toggle.value, Is.True);

            prop.Value = false;
            Assert.That(toggle.value, Is.False);

            binding.Dispose();
            prop.Value = true;
            Assert.That(toggle.value, Is.False);
        }

        private static void SendSubmit(VisualElement target)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = target;
            target.SendEvent(evt);
        }

        private static void SendCancel(VisualElement target)
        {
            using var evt = NavigationCancelEvent.GetPooled();
            evt.target = target;
            target.SendEvent(evt);
        }
    }
}
