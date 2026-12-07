using System;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.Testing;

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
        public void BuildInto_HasZeroLayoutViolationsAcrossStandardResolutions()
        {
            var toggleValue = true;
            var sliderValue = 3.5;
            var selectValue = "通常";
            var inputValue = "初期値";

            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("sample.reload", static () => { }));
            using var toggleReg = registry.Register(
                new DebugToggle("sample.godmode", () => toggleValue, v => toggleValue = v)
            );
            using var sliderReg = registry.Register(
                new DebugSlider("sample.timescale", 0, 5, () => sliderValue, v => sliderValue = v)
            );
            using var selectReg = registry.Register(
                new DebugSelect(
                    "sample.difficulty",
                    new[] { "簡単", "通常", "難しい" },
                    () => selectValue,
                    v => selectValue = v
                )
            );
            using var inputReg = registry.Register(
                new DebugInput("sample.playername", () => inputValue, v => inputValue = v)
            );

            var model = new DebugPanelModel(
                new IDebugSection[]
                {
                    new StubSection(
                        "アプリ状態",
                        new SampleState
                        {
                            Message =
                                "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。",
                        }
                    ),
                    new StubSection("プレイヤー", new SampleState { Message = "テストプレイヤー" }),
                },
                registry
            );
            model.Refresh();

            foreach (Vector2Int resolution in UiLayoutTestHarness.StandardResolutions)
            {
                using var harness = new UiLayoutTestHarness(resolution);
                using var tree = DebugPanelVisualTree.BuildInto(
                    harness.Root,
                    model,
                    static () => { },
                    UiLayoutTestHarness.TryGetOsFontDefinition()
                );
                tree.SetVisible(true);

                var violations = harness.Scan();
                Assert.That(
                    violations,
                    Is.Empty,
                    UiLayoutScanner.FormatReport("DebugPanel", resolution.x, resolution.y, violations)
                );
            }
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
