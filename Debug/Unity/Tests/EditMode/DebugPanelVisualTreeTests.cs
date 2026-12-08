using System;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelVisualTreeTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("DebugPanelVisualTreeTestsHost");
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
        public void BuildInto_DisplaysSectionsAndControls_AndWidgetsReachControls()
        {
            var invocations = 0;
            var toggleValue = false;
            var sliderValue = 2.0;
            var selectValue = "a";
            var inputValue = "initial";

            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("test.button", () => invocations++));
            using var toggleReg = registry.Register(
                new DebugToggle("test.toggle", () => toggleValue, v => toggleValue = v)
            );
            using var sliderReg = registry.Register(
                new DebugSlider("test.slider", 0, 10, () => sliderValue, v => sliderValue = v)
            );
            using var selectReg = registry.Register(
                new DebugSelect("test.select", new[] { "a", "b" }, () => selectValue, v => selectValue = v)
            );
            using var inputReg = registry.Register(new DebugInput("test.input", () => inputValue, v => inputValue = v));

            var model = new DebugPanelModel(
                new IDebugSection[] { new StubSection("sample", new SampleState { Message = "パネル表示" }) },
                registry
            );

            var closed = false;
            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, () => closed = true);
            tree.SetVisible(true);

            Assert.That(tree.IsVisible, Is.True);
            Assert.That(tree.DisplayedSectionText, Does.Contain("パネル表示"));
            Assert.That(tree.DisplayedControlCount, Is.EqualTo(5));

            var buttonRow = _root!.Q<VisualElement>("Control_test.button");
            Assert.That(buttonRow, Is.Not.Null);
            SendSubmit(buttonRow!.Q<Button>());
            Assert.That(invocations, Is.EqualTo(1));

            var toggleRow = _root.Q<VisualElement>("Control_test.toggle");
            Assert.That(toggleRow, Is.Not.Null);
            toggleRow!.Q<Toggle>().value = true;
            Assert.That(toggleValue, Is.True);

            var sliderRow = _root.Q<VisualElement>("Control_test.slider");
            Assert.That(sliderRow, Is.Not.Null);
            sliderRow!.Q<Slider>().value = 7f;
            Assert.That(sliderValue, Is.EqualTo(7.0));

            var selectRow = _root.Q<VisualElement>("Control_test.select");
            Assert.That(selectRow, Is.Not.Null);
            SendSubmit(selectRow!.Q<Button>());
            Assert.That(selectValue, Is.EqualTo("b"));

            var inputRow = _root.Q<VisualElement>("Control_test.input");
            Assert.That(inputRow, Is.Not.Null);
            inputRow!.Q<TextField>().value = "updated";
            Assert.That(inputValue, Is.EqualTo("updated"));

            SendSubmit(_root.Q<Button>(DebugPanelVisualTree.CloseButtonName));
            Assert.That(closed, Is.True);
        }

        [Test]
        public void BuildInto_ErrorSectionAndFailedControl_DisplayErrorState()
        {
            var registry = new DebugControlRegistry();
            using var failingReg = registry.Register(
                new DebugButton("fail.btn", () => throw new InvalidOperationException("control error"))
            );
            var model = new DebugPanelModel(
                new IDebugSection[] { new ThrowingSection("broken", "section error") },
                registry
            );

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            Assert.That(tree.DisplayedSectionText, Does.Contain("section error"));
            Assert.That(tree.DisplayedSectionTextColor, Is.EqualTo(DebugPanelUiFactory.ErrorTextColor));

            var buttonRow = _root!.Q<VisualElement>("Control_fail.btn");
            Assert.That(buttonRow, Is.Not.Null);
            SendSubmit(buttonRow!.Q<Button>());

            Assert.That(tree.DisplayedStatusText, Does.Contain("control error"));
        }

        [Test]
        public void BuildInto_CustomControl_RendersJsonFallbackAndInvokeButton()
        {
            var custom = new CustomTestControl("custom.combo");
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(custom);
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            var customRow = _root!.Q<VisualElement>("Control_custom.combo");
            Assert.That(customRow, Is.Not.Null);
            SendSubmit(customRow!.Q<Button>());
            Assert.That(custom.Invocations, Is.EqualTo(1));

            customRow = _root.Q<VisualElement>("Control_custom.combo");
            customRow!.Q<TextField>().value = "42";
            Assert.That(custom.Value, Is.EqualTo(42));

            customRow = _root.Q<VisualElement>("Control_custom.combo");
            customRow!.Q<TextField>().value = "{invalid";
            Assert.That(tree.DisplayedStatusText, Is.Not.Empty);
            Assert.That(custom.Value, Is.EqualTo(42));
        }

        [Test]
        public void BuildInto_AttachesBundledStyleSheet_AndHighlightsSelectedSection()
        {
            var registry = new DebugControlRegistry();
            var model = new DebugPanelModel(
                new IDebugSection[]
                {
                    new StubSection("alpha", new SampleState { Message = "A" }),
                    new StubSection("beta", new SampleState { Message = "B" }),
                },
                registry
            );

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            Assert.That(_root!.styleSheets.count, Is.GreaterThanOrEqualTo(1));

            var alphaButton = _root.Q<Button>("Button_alpha");
            var betaButton = _root.Q<Button>("Button_beta");
            Assert.That(alphaButton, Is.Not.Null);
            Assert.That(betaButton, Is.Not.Null);
            Assert.That(alphaButton!.ClassListContains("unitykits-debug-panel__section-item--selected"), Is.True);
            Assert.That(betaButton!.ClassListContains("unitykits-debug-panel__section-item--selected"), Is.False);

            SendSubmit(betaButton);
            Assert.That(alphaButton.ClassListContains("unitykits-debug-panel__section-item--selected"), Is.False);
            Assert.That(betaButton.ClassListContains("unitykits-debug-panel__section-item--selected"), Is.True);
            Assert.That(tree.DisplayedSectionText, Does.Contain("B"));
        }

        [Test]
        public void Dispose_RemovesPanelAndUnsubscribesButtonsAndModelEvents()
        {
            var captureCount = 0;
            var closedCount = 0;
            var model = new DebugPanelModel(
                new IDebugSection[] { new CountingSection("counter", () => ++captureCount) }
            );

            var tree = DebugPanelVisualTree.BuildInto(_root!, model, () => closedCount++);
            tree.SetVisible(true);

            var panel = _root!.Q<VisualElement>(DebugPanelVisualTree.PanelName);
            var refreshButton = _root.Q<Button>(DebugPanelVisualTree.RefreshButtonName);
            var closeButton = _root.Q<Button>(DebugPanelVisualTree.CloseButtonName);
            Assert.That(panel, Is.Not.Null);
            Assert.That(refreshButton, Is.Not.Null);
            Assert.That(closeButton, Is.Not.Null);

            var capturesBeforeDispose = captureCount;
            var textBeforeDispose = tree.DisplayedSectionText;

            tree.Dispose();

            Assert.That(tree.IsVisible, Is.False);
            Assert.That(panel!.parent, Is.Null);
            Assert.That(_root.Q<VisualElement>(DebugPanelVisualTree.PanelName), Is.Null);

            SendSubmit(closeButton!);
            Assert.That(closedCount, Is.EqualTo(0));

            SendSubmit(refreshButton!);
            Assert.That(captureCount, Is.EqualTo(capturesBeforeDispose));

            model.Refresh();
            Assert.That(captureCount, Is.EqualTo(capturesBeforeDispose + 1));
            Assert.That(tree.DisplayedSectionText, Is.EqualTo(textBeforeDispose));
        }

        [Test]
        public void BuildInto_SliderAtFloatRoundedUpperBound_ClampsAndSucceeds()
        {
            var value = 0.0;
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(new DebugSlider("tiny.slider", 0.0, 0.1, () => value, v => value = v));
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            var slider = _root!.Q<VisualElement>("Control_tiny.slider").Q<Slider>();
            slider.value = slider.highValue;

            Assert.That(model.LastResult, Is.Not.Null);
            Assert.That(model.LastResult!.Value.IsSuccess, Is.True);
            Assert.That(value, Is.EqualTo(0.1));
            Assert.That(tree.DisplayedStatusText, Is.Empty);
        }

        [Test]
        public void BuildInto_SliderOutsideFloatRange_FallsBackToTextField()
        {
            var value = 1e100;
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(new DebugSlider("huge.slider", 0.0, 1e300, () => value, v => value = v));
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            var row = _root!.Q<VisualElement>("Control_huge.slider");
            Assert.That(row, Is.Not.Null);
            Assert.That(row!.Q<Slider>(), Is.Null);
            var textField = row.Q<TextField>();
            Assert.That(textField, Is.Not.Null);

            textField!.value = "1e200";
            Assert.That(model.LastResult!.Value.IsSuccess, Is.True);
            Assert.That(value, Is.EqualTo(1e200));
        }

        [Test]
        public void BuildInto_TextFieldInput_PreservesSameTextFieldInstance()
        {
            var inputValue = "initial";
            var custom = new CustomTestControl("custom.combo");
            var registry = new DebugControlRegistry();
            using var inputReg = registry.Register(new DebugInput("test.input", () => inputValue, v => inputValue = v));
            using var customReg = registry.Register(custom);
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            var inputField = _root!.Q<VisualElement>("Control_test.input").Q<TextField>();
            inputField.value = "next";
            Assert.That(inputValue, Is.EqualTo("next"));
            Assert.That(_root.Q<VisualElement>("Control_test.input").Q<TextField>(), Is.SameAs(inputField));
            Assert.That(inputField.parent, Is.Not.Null);

            var customField = _root.Q<VisualElement>("Control_custom.combo").Q<TextField>();
            customField.value = "99";
            Assert.That(custom.Value, Is.EqualTo(99));
            Assert.That(_root.Q<VisualElement>("Control_custom.combo").Q<TextField>(), Is.SameAs(customField));
            Assert.That(customField.parent, Is.Not.Null);
        }

        [Test]
        public void BuildInto_NonInteractableControls_DisableWidgets()
        {
            var toggleValue = false;
            var sliderValue = 1.0;
            var selectValue = "a";
            var inputValue = "text";
            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(
                new DebugButton("disabled.button", () => { }, isInteractable: () => false)
            );
            using var toggleReg = registry.Register(
                new DebugToggle("disabled.toggle", () => toggleValue, v => toggleValue = v, isInteractable: () => false)
            );
            using var sliderReg = registry.Register(
                new DebugSlider(
                    "disabled.slider",
                    0,
                    10,
                    () => sliderValue,
                    v => sliderValue = v,
                    isInteractable: () => false
                )
            );
            using var selectReg = registry.Register(
                new DebugSelect(
                    "disabled.select",
                    new[] { "a", "b" },
                    () => selectValue,
                    v => selectValue = v,
                    isInteractable: () => false
                )
            );
            using var inputReg = registry.Register(
                new DebugInput("disabled.input", () => inputValue, v => inputValue = v, isInteractable: () => false)
            );

            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);
            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            Assert.That(_root!.Q<VisualElement>("Control_disabled.button").Q<Button>().enabledSelf, Is.False);
            Assert.That(_root.Q<VisualElement>("Control_disabled.toggle").Q<Toggle>().enabledSelf, Is.False);
            Assert.That(_root.Q<VisualElement>("Control_disabled.slider").Q<Slider>().enabledSelf, Is.False);
            Assert.That(_root.Q<VisualElement>("Control_disabled.select").Q<Button>().enabledSelf, Is.False);
            Assert.That(_root.Q<VisualElement>("Control_disabled.input").Q<TextField>().enabledSelf, Is.False);
        }

        private static void SendSubmit(Button button)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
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

        private sealed class CountingSection : IDebugSection
        {
            private readonly Func<int> _capture;

            public CountingSection(string name, Func<int> capture)
            {
                Name = name;
                _capture = capture;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() =>
                JsonSerializer.SerializeToElement(new SampleState { Message = $"count:{_capture()}" });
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
