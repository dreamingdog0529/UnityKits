#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityKits.RefinedUGUI.SignalRouter;
using UnityKits.SignalRouter.Adapter.Unity;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedUiSignalBinderTests
    {
        private readonly List<GameObject> _roots = new();
        private ControlCatalog _catalog = null!;
        private RefinedUiSignalBinder _binder = null!;

        [SetUp]
        public void SetUp()
        {
            _catalog = new ControlCatalog(ImmutableArray.Create(new SecurityDomainId("test-domain")));
            _binder = new RefinedUiSignalBinder(_catalog);
        }

        [TearDown]
        public void TearDown()
        {
            _binder.Dispose();
            foreach (var root in _roots)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void BindButton_RegistersAButtonControlWithInvoke()
        {
            var button = CreateButton();

            using var binding = _binder.BindButton("ok-button", button);

            var descriptor = Describe("ok-button");
            Assert.IsNotNull(descriptor);
            Assert.AreEqual(ControlKind.Button, descriptor!.Kind);
            Assert.AreEqual(ControlOperations.Invoke, descriptor.Operations);
            Assert.IsTrue(descriptor.Interactable);
        }

        [Test]
        public void ButtonControl_TryInvoke_ClicksTheButton()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            using var binding = _binder.BindButton("ok-button", button);

            Assert.IsTrue(_catalog.TryGet("ok-button", out var control));
            var invoked = control.TryInvoke(out var error);

            Assert.IsTrue(invoked, error);
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void ButtonControl_TryInvoke_WhenNotInteractable_FailsWithoutClicking()
        {
            var button = CreateButton();
            button.IsInteractable = false;
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            using var binding = _binder.BindButton("ok-button", button);

            Assert.IsFalse(Describe("ok-button")!.Interactable);
            Assert.IsTrue(_catalog.TryGet("ok-button", out var control));
            var invoked = control.TryInvoke(out _);

            Assert.IsFalse(invoked);
            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void ButtonControl_TryInvoke_WhenDestroyed_FailsWithoutThrowing()
        {
            var button = CreateButton();
            using var binding = _binder.BindButton("ok-button", button);
            UnityEngine.Object.DestroyImmediate(button.gameObject);
            _roots.Clear();

            Assert.IsTrue(_catalog.TryGet("ok-button", out var control));
            Assert.IsFalse(control.TryInvoke(out _));
        }

        [Test]
        public void ButtonBecomingNonInteractable_RefreshesThePublishedDescriptor()
        {
            var button = CreateButton();
            using var binding = _binder.BindButton("ok-button", button);
            Assert.IsTrue(Describe("ok-button")!.Interactable);

            button.IsInteractable = false;

            Assert.IsFalse(Describe("ok-button")!.Interactable);
        }

        [Test]
        public void ToggleStateChange_RefreshesThePublishedValue()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsFalse(Describe("sound-toggle")!.Value!.Value.AsBoolean);

            toggle.SetIsOn(true);

            Assert.IsTrue(Describe("sound-toggle")!.Value!.Value.AsBoolean);
        }

        [Test]
        public void ToggleControl_TrySetValue_SetsIsOn()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsTrue(_catalog.TryGet("sound-toggle", out var control));

            var applied = control.TrySetValue(FieldValue.Of(true), out var error);

            Assert.IsTrue(applied, error);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleControl_TrySetValue_WhenNotInteractable_Fails()
        {
            var toggle = CreateToggle();
            toggle.IsInteractable = false;
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsTrue(_catalog.TryGet("sound-toggle", out var control));

            var applied = control.TrySetValue(FieldValue.Of(true), out _);

            Assert.IsFalse(applied);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleControl_TrySetValue_WithANonBoolean_FailsAndLeavesTheToggle()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsTrue(_catalog.TryGet("sound-toggle", out var control));

            var applied = control.TrySetValue(FieldValue.Of("on"), out _);

            Assert.IsFalse(applied);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleControl_TrySetValue_WhenTheGroupRefusesDeselection_FailsAndStaysOn()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var secondBinding = _binder.BindToggle("second", second);
            first.SetIsOn(true);
            Assert.IsTrue(_catalog.TryGet("first", out var control));

            var applied = control.TrySetValue(FieldValue.Of(false), out _);

            Assert.IsFalse(applied);
            Assert.IsTrue(first.IsOn.CurrentValue);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void GroupControl_WithExplicitOptions_PublishesOptionsAndSelectionWithoutPreBindingMembers()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var options = new Dictionary<string, RefinedToggle> { { "audio", first }, { "controls", second } };

            using var groupBinding = _binder.BindToggleGroup("tabs", group, options);

            var descriptor = Describe("tabs");
            Assert.IsNotNull(descriptor);
            Assert.AreEqual(ControlKind.Select, descriptor!.Kind);
            Assert.AreEqual(new[] { "audio", "controls" }, ((SelectSpec)descriptor.Spec).Options);
            Assert.IsFalse(descriptor.Value.HasValue);

            group.Select(second);

            Assert.AreEqual("controls", Describe("tabs")!.Value!.Value.AsString);
        }

        [Test]
        public void GroupControl_TrySetValue_SelectsTheNamedOption()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var options = new Dictionary<string, RefinedToggle> { { "audio", first }, { "controls", second } };
            using var groupBinding = _binder.BindToggleGroup("tabs", group, options);
            Assert.IsTrue(_catalog.TryGet("tabs", out var control));

            var applied = control.TrySetValue(FieldValue.Of("controls"), out var error);

            Assert.IsTrue(applied, error);
            Assert.AreSame(second, group.SelectedToggle.CurrentValue);
            Assert.IsTrue(second.IsOn.CurrentValue);
            Assert.IsFalse(first.IsOn.CurrentValue);
        }

        [Test]
        public void GroupControl_TrySetValue_WithAnUnknownOption_FailsAndKeepsTheSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var options = new Dictionary<string, RefinedToggle> { { "audio", first } };
            using var groupBinding = _binder.BindToggleGroup("tabs", group, options);
            group.Select(first);
            Assert.IsTrue(_catalog.TryGet("tabs", out var control));

            var applied = control.TrySetValue(FieldValue.Of("missing"), out _);

            Assert.IsFalse(applied);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void BindToggleGroup_WithEmptyOptions_Throws()
        {
            var group = CreateGroup();
            var options = new Dictionary<string, RefinedToggle>();

            Assert.Throws<ArgumentException>(() => _binder.BindToggleGroup("tabs", group, options));
        }

        [Test]
        public void BindSlider_RegistersASliderControlWithSetValueAndSpec()
        {
            var slider = CreateSlider();

            using var binding = _binder.BindSlider("volume-slider", slider);

            var descriptor = Describe("volume-slider");
            Assert.IsNotNull(descriptor);
            Assert.AreEqual(ControlKind.Slider, descriptor!.Kind);
            Assert.AreEqual(ControlOperations.SetValue, descriptor.Operations);
            Assert.IsTrue(descriptor.Interactable);
            Assert.AreEqual(0.0, descriptor.Value!.Value.AsFloat);
            var spec = (SliderSpec)descriptor.Spec;
            Assert.AreEqual(0.0, spec.Min);
            Assert.AreEqual(1.0, spec.Max);
            Assert.IsFalse(spec.Step.HasValue);
        }

        [Test]
        public void SliderValueChange_RefreshesThePublishedValue()
        {
            var slider = CreateSlider();
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.AreEqual(0.0, Describe("volume-slider")!.Value!.Value.AsFloat);

            slider.SetValue(0.5f);

            Assert.AreEqual(0.5, Describe("volume-slider")!.Value!.Value.AsFloat, 0.0001);
        }

        [Test]
        public void SliderBecomingNonInteractable_RefreshesThePublishedDescriptorAndRefusesSetValue()
        {
            var slider = CreateSlider();
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.IsTrue(Describe("volume-slider")!.Interactable);

            slider.IsInteractable = false;

            Assert.IsFalse(Describe("volume-slider")!.Interactable);
            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));
            Assert.IsFalse(control.TrySetValue(FieldValue.Of(0.5), out _));
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderControl_TrySetValue_SetsTheValueFromAFloat()
        {
            var slider = CreateSlider();
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));

            var applied = control.TrySetValue(FieldValue.Of(0.75), out var error);

            Assert.IsTrue(applied, error);
            Assert.AreEqual(0.75f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void SliderControl_TrySetValue_AcceptsAnInteger()
        {
            var slider = CreateSlider();
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));

            var applied = control.TrySetValue(FieldValue.Of(1L), out var error);

            Assert.IsTrue(applied, error);
            Assert.AreEqual(1f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderControl_TrySetValue_OutOfRange_FailsAndLeavesTheValue()
        {
            var slider = CreateSlider();
            slider.SetValue(0.25f);
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));

            var applied = control.TrySetValue(FieldValue.Of(2.0), out _);

            Assert.IsFalse(applied);
            Assert.AreEqual(0.25f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderControl_TrySetValue_WithAString_FailsAndLeavesTheValue()
        {
            var slider = CreateSlider();
            using var binding = _binder.BindSlider("volume-slider", slider);
            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));

            var applied = control.TrySetValue(FieldValue.Of("loud"), out _);

            Assert.IsFalse(applied);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderControl_WholeNumbers_TheSpecCarriesTheStepAndSnaps()
        {
            var slider = CreateSlider();
            slider.WholeNumbers = true;
            using var binding = _binder.BindSlider("volume-slider", slider);

            var spec = (SliderSpec)Describe("volume-slider")!.Spec;
            Assert.AreEqual(1.0, spec.Step!.Value);

            Assert.IsTrue(_catalog.TryGet("volume-slider", out var control));
            var applied = control.TrySetValue(FieldValue.Of(0.6), out var error);

            Assert.IsTrue(applied, error);
            Assert.AreEqual(1f, slider.Value.CurrentValue);
        }

        [Test]
        public void ButtonControl_WhenInputBlockedFlips_CachedAvailabilityFollows()
        {
            var groupRoot = new GameObject("Group");
            _roots.Add(groupRoot);
            var group = groupRoot.AddComponent<RefinedGroup>();
            var button = CreateButton();
            button.transform.SetParent(groupRoot.transform, false);
            using var binding = _binder.BindButton("ok-button", button);

            Assert.IsTrue(Describe("ok-button")!.Interactable);

            group.BlocksRaycasts = false;
            Assert.IsFalse(Describe("ok-button")!.Interactable);

            group.BlocksRaycasts = true;
            Assert.IsTrue(Describe("ok-button")!.Interactable);
        }

        [Test]
        public void DisposingABinding_UnregistersTheControl()
        {
            var button = CreateButton();
            var binding = _binder.BindButton("ok-button", button);
            Assert.IsTrue(_catalog.TryGet("ok-button", out _));

            binding.Dispose();

            Assert.IsFalse(_catalog.TryGet("ok-button", out _));
            Assert.IsNull(Describe("ok-button"));
        }

        [Test]
        public void DisposingTheBinder_UnregistersEverything()
        {
            var button = CreateButton();
            var toggle = CreateToggle();
            _binder.BindButton("ok-button", button);
            _binder.BindToggle("sound-toggle", toggle);

            _binder.Dispose();

            Assert.IsFalse(_catalog.TryGet("ok-button", out _));
            Assert.IsFalse(_catalog.TryGet("sound-toggle", out _));
        }

        [Test]
        public void Logger_ReceivesWarningWhenOperationRefused()
        {
            var logger = new RecordingLogger();
            using var binder = new RefinedUiSignalBinder(_catalog, logger);
            var button = CreateButton();
            button.IsInteractable = false;
            using var binding = binder.BindButton("logged-button", button);

            Assert.IsTrue(_catalog.TryGet("logged-button", out var control));
            Assert.IsFalse(control.TryInvoke(out _));
            Assert.AreEqual(1, logger.WarningCount);
        }

        private ControlDescriptor? Describe(string id)
        {
            foreach (var descriptor in _catalog.Controls)
            {
                if (descriptor.Id == id)
                {
                    return descriptor;
                }
            }

            return null;
        }

        private RefinedButton CreateButton()
        {
            var gameObject = new GameObject("Button");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedButton>();
        }

        private RefinedToggle CreateToggle()
        {
            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggle>();
        }

        private RefinedSlider CreateSlider()
        {
            var gameObject = new GameObject("Slider");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedSlider>();
        }

        private RefinedToggleGroup CreateGroup()
        {
            var gameObject = new GameObject("Group");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggleGroup>();
        }

        private RefinedToggle CreateGroupedToggle(RefinedToggleGroup group)
        {
            var toggle = CreateToggle();
            toggle.Group = group;
            return toggle;
        }

        private sealed class RecordingLogger : ILogger<RefinedUiSignalBinder>
        {
            public int WarningCount { get; private set; }

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                {
                    WarningCount++;
                }
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
#endif
