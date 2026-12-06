#if UNITYKITS_UI_SIGNALROUTER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.SignalRouter;
using UnityKits.UI.SignalRouter;

namespace UnityKits.UI.Tests
{
    public sealed class UiToolkitSignalBinderTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiToolkitSignalBinderTestsHost");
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
        public void BindButton_InvokesClicked_AndRefusesWhenBlockedOrDisabled()
        {
            var container = new VisualElement();
            var button = new Button();
            container.Add(button);
            _root!.Add(container);

            var clicked = 0;
            button.clicked += () => clicked++;

            using var group = new UiGroup(container);
            using var router = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            var logger = new RecordingLogger<UiToolkitSignalBinder>();
            using var binder = new UiToolkitSignalBinder(router, logger);
            using var reg = binder.BindButton("ui.ok", button, "OK");

            Assert.That(router.TryGetNode("ui.ok", out var node), Is.True);
            Assert.That(node!.IsEnabled, Is.True);

            var ok = router.InvokeAsync("ui.ok").GetAwaiter().GetResult();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(clicked, Is.EqualTo(1));

            group.IsInputBlocked = true;
            Assert.That(router.TryGetNode("ui.ok", out var blockedNode), Is.True);
            Assert.That(blockedNode!.IsEnabled, Is.False);

            var refused = router.InvokeAsync("ui.ok").GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(refused.ErrorMessage, Does.Contain("not interactable"));
            Assert.That(logger.WarningCount, Is.EqualTo(1));
        }

        [Test]
        public void BindToggle_SetsValueAndRefusesWrongTypeOrGroupRejection()
        {
            var a = new Toggle();
            var b = new Toggle();
            _root!.Add(a);
            _root.Add(b);

            using var group = new ToggleGroupController(allowEmptySelection: false);
            group.Add(a);
            group.Add(b);
            group.Select(a);

            using var router = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            using var binder = new UiToolkitSignalBinder(router);
            using var reg = binder.BindToggle("ui.toggle.a", a);

            var wrongType = router.SetValueAsync("ui.toggle.a", SignalValue.From("invalid")).GetAwaiter().GetResult();
            Assert.That(wrongType.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(wrongType.ErrorMessage, Does.Contain("boolean"));

            var refused = router.SetValueAsync("ui.toggle.a", SignalValue.From(false)).GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(refused.ErrorMessage, Does.Contain("refused"));

            group.AllowEmptySelection = true;
            var ok = router.SetValueAsync("ui.toggle.a", SignalValue.From(false)).GetAwaiter().GetResult();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(a.value, Is.False);
        }

        [Test]
        public void BindSliderAndSliderInt_NormalizesAndValidatesRange()
        {
            var slider = new Slider(0f, 10f);
            var sliderInt = new SliderInt(1, 5);
            _root!.Add(slider);
            _root.Add(sliderInt);

            using var router = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            using var binder = new UiToolkitSignalBinder(router);
            using var sliderReg = binder.BindSlider("ui.volume", slider);
            using var intReg = binder.BindSliderInt("ui.level", sliderInt);

            Assert.That(router.SetValueAsync("ui.volume", SignalValue.From(6.5)).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(slider.value, Is.EqualTo(6.5f).Within(0.001f));
            Assert.That(router.SetValueAsync("ui.volume", SignalValue.From(99.0)).GetAwaiter().GetResult().IsSuccess, Is.False);

            Assert.That(router.SetValueAsync("ui.level", SignalValue.From(3.0)).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(router.SetValueAsync("ui.level", SignalValue.From(2.6)).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(router.SetValueAsync("ui.level", SignalValue.From(99.0)).GetAwaiter().GetResult().IsSuccess, Is.False);
        }

        [Test]
        public void BindRadioButtonGroupDropdownAndToggleGroup_SelectsOptions()
        {
            var radio = new RadioButtonGroup("Mode", new List<string> { "Easy", "Hard" });
            var dropdown = new DropdownField("Lang", new List<string> { "ja", "en" }, 0);
            var toggleA = new Toggle();
            var toggleB = new Toggle();
            _root!.Add(radio);
            _root.Add(dropdown);
            _root.Add(toggleA);
            _root.Add(toggleB);

            using var toggleGroup = new ToggleGroupController();
            toggleGroup.Add(toggleA);
            toggleGroup.Add(toggleB);

            using var router = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            using var binder = new UiToolkitSignalBinder(router);
            using var r1 = binder.BindRadioButtonGroup("ui.mode", radio, new[] { "easy", "hard" });
            using var r2 = binder.BindDropdown("ui.lang", dropdown);
            using var r3 = binder.BindToggleGroup("ui.tab", toggleGroup, new Dictionary<string, Toggle> { ["a"] = toggleA, ["b"] = toggleB });

            Assert.That(router.SetValueAsync("ui.mode", SignalValue.From("hard")).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(radio.value, Is.EqualTo(1));
            Assert.That(router.SetValueAsync("ui.mode", SignalValue.From("unknown")).GetAwaiter().GetResult().IsSuccess, Is.False);

            Assert.That(router.SetValueAsync("ui.lang", SignalValue.From("en")).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(dropdown.value, Is.EqualTo("en"));

            Assert.That(router.SetValueAsync("ui.tab", SignalValue.From("b")).GetAwaiter().GetResult().IsSuccess, Is.True);
            Assert.That(toggleGroup.SelectedToggle.CurrentValue, Is.SameAs(toggleB));
        }

        [Test]
        public void Dispose_UnregistersControlsAndThrowsOnFurtherBind()
        {
            var button = new Button();
            _root!.Add(button);

            using var router = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            var binder = new UiToolkitSignalBinder(router);
            binder.BindButton("ui.close", button);
            Assert.That(router.TryGetNode("ui.close", out _), Is.True);

            binder.Dispose();
            Assert.That(router.TryGetNode("ui.close", out _), Is.False);
            Assert.Throws<ObjectDisposedException>(() => binder.BindButton("ui.again", button));
        }

        private sealed class RecordingLogger<T> : ILogger<T>
        {
            public int WarningCount { get; private set; }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                    WarningCount++;
            }
        }
    }
}
#endif
