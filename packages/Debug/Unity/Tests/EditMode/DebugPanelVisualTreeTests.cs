using System;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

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
        public void BuildInto_DisplaysSectionsAndNodes_AndWidgetsReachSignalHost()
        {
            var invocations = 0;
            var toggleValue = false;
            var sliderValue = 2.0;
            var selectValue = "a";
            var inputValue = "initial";

            using var signalHost = SignalHost.Create().Build();
            using var reg = signalHost
                .Scope()
                .AddButton("test.button", () => invocations++)
                .AddToggle("test.toggle", () => toggleValue, v => toggleValue = v)
                .AddSlider("test.slider", 0, 10, () => sliderValue, v => sliderValue = v)
                .AddSelect("test.select", new[] { "a", "b" }, () => selectValue, v => selectValue = v)
                .AddInput("test.input", () => inputValue, v => inputValue = v)
                .AddSection("sample", () => new SampleState { Message = "パネル表示" })
                .Build();

            var model = new DebugPanelModel(signalHost);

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
        public void BuildInto_ErrorSectionAndFailedNode_DisplayErrorState()
        {
            using var signalHost = SignalHost.Create().Build();
            using var reg = signalHost
                .Scope()
                .AddButton("fail.btn", () => throw new InvalidOperationException("control error"))
                .AddSection(new ThrowingSection("broken", "section error"))
                .Build();

            var model = new DebugPanelModel(signalHost);
            using var tree = DebugPanelVisualTree.BuildInto(_root!, model, static () => { });
            tree.SetVisible(true);

            Assert.That(tree.DisplayedSectionText, Does.Contain("section error"));
            Assert.That(tree.DisplayedSectionTextColor, Is.EqualTo(DebugPanelUiFactory.ErrorTextColor));

            var buttonRow = _root!.Q<VisualElement>("Control_fail.btn");
            Assert.That(buttonRow, Is.Not.Null);
            SendSubmit(buttonRow!.Q<Button>());

            Assert.That(tree.DisplayedStatusText, Does.Contain("control error"));
        }

        private static void SendSubmit(VisualElement element)
        {
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = element;
            element.SendEvent(submit);
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }

        private sealed class ThrowingSection : ISignalSection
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
    }
}
