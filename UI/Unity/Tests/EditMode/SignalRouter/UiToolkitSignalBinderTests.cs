#if UNITYKITS_UI_SIGNALROUTER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Unity;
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
            var catalog = new ControlCatalog();
            var logger = new RecordingLogger<UiToolkitSignalBinder>();
            using var binder = new UiToolkitSignalBinder(catalog, logger);
            using var reg = binder.BindButton("ui.ok", button, "OK");

            Assert.That(catalog.TryGet("ui.ok", out var control), Is.True);
            Assert.That(control!.Describe().Interactable, Is.True);
            Assert.That(control.TryInvoke(out var error), Is.True);
            Assert.That(error, Is.Empty);
            Assert.That(clicked, Is.EqualTo(1));

            group.IsInputBlocked = true;
            Assert.That(control.Describe().Interactable, Is.False);
            Assert.That(control.TryInvoke(out error), Is.False);
            Assert.That(error, Does.Contain("not interactable"));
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

            var catalog = new ControlCatalog();
            using var binder = new UiToolkitSignalBinder(catalog);
            using var reg = binder.BindToggle("ui.toggle.a", a);

            Assert.That(catalog.TryGet("ui.toggle.a", out var control), Is.True);
            Assert.That(control!.TrySetValue(FieldValue.Of("invalid"), out var typeError), Is.False);
            Assert.That(typeError, Does.Contain("boolean"));

            Assert.That(control.TrySetValue(FieldValue.Of(false), out var groupError), Is.False);
            Assert.That(groupError, Does.Contain("refused"));

            group.AllowEmptySelection = true;
            Assert.That(control.TrySetValue(FieldValue.Of(false), out var okError), Is.True);
            Assert.That(okError, Is.Empty);
            Assert.That(a.value, Is.False);
        }

        [Test]
        public void BindSliderAndSliderInt_NormalizesAndValidatesRange()
        {
            var slider = new Slider(0f, 10f);
            var sliderInt = new SliderInt(1, 5);
            _root!.Add(slider);
            _root.Add(sliderInt);

            var catalog = new ControlCatalog();
            using var binder = new UiToolkitSignalBinder(catalog);
            using var sliderReg = binder.BindSlider("ui.volume", slider);
            using var intReg = binder.BindSliderInt("ui.level", sliderInt);

            Assert.That(catalog.TryGet("ui.volume", out var sliderControl), Is.True);
            Assert.That(sliderControl!.TrySetValue(FieldValue.Of(6.5), out _), Is.True);
            Assert.That(slider.value, Is.EqualTo(6.5f).Within(0.001f));
            Assert.That(sliderControl.TrySetValue(FieldValue.Of(99.0), out _), Is.False);

            Assert.That(catalog.TryGet("ui.level", out var intControl), Is.True);
            Assert.That(intControl!.TrySetValue(FieldValue.Of(3.0), out _), Is.True);
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(intControl.TrySetValue(FieldValue.Of(2.6), out _), Is.True);
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(intControl.TrySetValue(FieldValue.Of(99.0), out _), Is.False);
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

            var catalog = new ControlCatalog();
            using var binder = new UiToolkitSignalBinder(catalog);
            using var r1 = binder.BindRadioButtonGroup("ui.mode", radio, new[] { "easy", "hard" });
            using var r2 = binder.BindDropdown("ui.lang", dropdown);
            using var r3 = binder.BindToggleGroup("ui.tab", toggleGroup, new Dictionary<string, Toggle> { ["a"] = toggleA, ["b"] = toggleB });

            Assert.That(catalog.TryGet("ui.mode", out var modeControl), Is.True);
            Assert.That(modeControl!.TrySetValue(FieldValue.Of("hard"), out _), Is.True);
            Assert.That(radio.value, Is.EqualTo(1));
            Assert.That(modeControl.TrySetValue(FieldValue.Of("unknown"), out _), Is.False);

            Assert.That(catalog.TryGet("ui.lang", out var langControl), Is.True);
            Assert.That(langControl!.TrySetValue(FieldValue.Of("en"), out _), Is.True);
            Assert.That(dropdown.value, Is.EqualTo("en"));

            Assert.That(catalog.TryGet("ui.tab", out var tabControl), Is.True);
            Assert.That(tabControl!.TrySetValue(FieldValue.Of("b"), out _), Is.True);
            Assert.That(toggleGroup.SelectedToggle.CurrentValue, Is.SameAs(toggleB));
        }

        [Test]
        public void Dispose_UnregistersControlsAndThrowsOnFurtherBind()
        {
            var button = new Button();
            _root!.Add(button);

            var catalog = new ControlCatalog();
            var binder = new UiToolkitSignalBinder(catalog);
            binder.BindButton("ui.close", button);
            Assert.That(catalog.TryGet("ui.close", out _), Is.True);

            binder.Dispose();
            Assert.That(catalog.TryGet("ui.close", out _), Is.False);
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
