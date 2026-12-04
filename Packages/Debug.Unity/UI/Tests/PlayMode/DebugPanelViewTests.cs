using System;
using System.Collections;
using System.Text.Json;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysSectionsAndControls_AndWidgetsReachControls()
        {
            var invocations = 0;
            var toggleValue = false;
            var sliderValue = 2.0;
            var selectValue = "a";
            var inputValue = "initial";

            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("test.button", () => invocations++));
            using var toggleReg = registry.Register(new DebugToggle("test.toggle", () => toggleValue, v => toggleValue = v));
            using var sliderReg = registry.Register(new DebugSlider("test.slider", 0, 10, () => sliderValue, v => sliderValue = v));
            using var selectReg = registry.Register(new DebugSelect("test.select", new[] { "a", "b" }, () => selectValue, v => selectValue = v));
            using var inputReg = registry.Register(new DebugInput("test.input", () => inputValue, v => inputValue = v));

            using var model = new DebugPanelModel(new IDebugSection[] { new StubSection("sample", new SampleState { Message = "パネル表示" }) }, registry);

            var gameObject = new GameObject("DebugPanelViewTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                Assert.That(view.SortingOrder, Is.EqualTo(DebugPanelView.DefaultSortingOrder));
                view.SortingOrder = 3000;
                view.Initialize(model);
                Assert.That(view.IsVisible, Is.False);
                Assert.That(view.CanvasSortingOrder, Is.EqualTo(3000));

                view.SortingOrder = 2500;
                Assert.That(view.CanvasSortingOrder, Is.EqualTo(2500));

                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedSectionText, Does.Contain("パネル表示"));
                Assert.That(view.DisplayedControlCount, Is.EqualTo(5));

                var buttonRow = FindDescendant(gameObject.transform, "Control_test.button");
                Assert.That(buttonRow, Is.Not.Null);
                buttonRow!.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(invocations, Is.EqualTo(1));

                yield return null;

                var toggleRow = FindDescendant(gameObject.transform, "Control_test.toggle");
                Assert.That(toggleRow, Is.Not.Null);
                toggleRow!.GetComponentInChildren<Toggle>().isOn = true;
                Assert.That(toggleValue, Is.True);

                yield return null;

                var sliderRow = FindDescendant(gameObject.transform, "Control_test.slider");
                Assert.That(sliderRow, Is.Not.Null);
                sliderRow!.GetComponentInChildren<Slider>().value = 7f;
                Assert.That(sliderValue, Is.EqualTo(7.0));

                var selectRow = FindDescendant(gameObject.transform, "Control_test.select");
                Assert.That(selectRow, Is.Not.Null);
                selectRow!.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(selectValue, Is.EqualTo("b"));

                yield return null;

                var inputRow = FindDescendant(gameObject.transform, "Control_test.input");
                Assert.That(inputRow, Is.Not.Null);
                inputRow!.GetComponentInChildren<TMP_InputField>().onEndEdit.Invoke("updated");
                Assert.That(inputValue, Is.EqualTo("updated"));

                view.Toggle();
                Assert.That(view.IsVisible, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Show_ErrorSectionAndFailedControl_DisplayErrorState()
        {
            var registry = new DebugControlRegistry();
            using var failingReg = registry.Register(new DebugButton("fail.btn", () => throw new InvalidOperationException("control error")));
            using var model = new DebugPanelModel(new IDebugSection[] { new ThrowingSection("broken", "section error") }, registry);

            var gameObject = new GameObject("DebugPanelViewErrorTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.DisplayedSectionText, Does.Contain("section error"));
                Assert.That(view.DisplayedSectionTextColor, Is.EqualTo(DebugPanelUiFactory.ErrorTextColor));

                var buttonRow = FindDescendant(gameObject.transform, "Control_fail.btn");
                Assert.That(buttonRow, Is.Not.Null);
                buttonRow!.GetComponentInChildren<Button>().onClick.Invoke();

                Assert.That(view.DisplayedStatusText, Does.Contain("control error"));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Show_CustomControl_RendersJsonFallbackAndInvokeButton()
        {
            var custom = new CustomTestControl("custom.combo");
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(custom);
            using var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var gameObject = new GameObject("DebugPanelViewCustomTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model, fontAsset: null);
                view.Show();
                yield return null;

                var customRow = FindDescendant(gameObject.transform, "Control_custom.combo");
                Assert.That(customRow, Is.Not.Null);

                customRow!.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(custom.Invocations, Is.EqualTo(1));

                yield return null;

                customRow = FindDescendant(gameObject.transform, "Control_custom.combo");
                customRow!.GetComponentInChildren<TMP_InputField>().onEndEdit.Invoke("42");
                Assert.That(custom.Value, Is.EqualTo(42));

                yield return null;

                customRow = FindDescendant(gameObject.transform, "Control_custom.combo");
                customRow!.GetComponentInChildren<TMP_InputField>().onEndEdit.Invoke("{invalid");
                Assert.That(view.DisplayedStatusText, Is.Not.Empty);
                Assert.That(custom.Value, Is.EqualTo(42));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        private static Transform? FindDescendant(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name)
                    return child;

                var found = FindDescendant(child, name);
                if (found != null)
                    return found;
            }

            return null;
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }

        private sealed class StubSection : IDebugSection
        {
            private readonly object _state;

            public StubSection(string name, object state)
            {
                Name = name;
                _state = state;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
        }

        private sealed class ThrowingSection : IDebugSection
        {
            private readonly string _message;

            public ThrowingSection(string name, string message)
            {
                Name = name;
                _message = message;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => throw new InvalidOperationException(_message);
        }

        private sealed class CustomTestControl : DebugValueControl<int>, IDebugInvokable
        {
            private int _value = 1;

            public CustomTestControl(string id)
                : base(id) { }

            public int Invocations { get; private set; }

            protected override int GetValue() => _value;

            protected override void ApplyValue(int value) => _value = value;

            public DebugControlResult Invoke()
            {
                Invocations++;
                return DebugControlResult.Ok;
            }
        }
    }
}
