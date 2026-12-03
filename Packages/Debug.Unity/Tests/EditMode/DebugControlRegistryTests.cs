using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugControlRegistryTests
    {
        [Test]
        public void Register_ThenTryGet_ReturnsSameControl()
        {
            var registry = new DebugRegistry<IDebugControl>();
            var control = new DummyControl("test/button");

            using var registration = registry.Register(control);

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(control));
        }

        [Test]
        public void Register_DuplicateId_Throws()
        {
            var registry = new DebugRegistry<IDebugControl>();
            using var first = registry.Register(new DummyControl("test/button"));

            Assert.Throws<InvalidOperationException>(() => registry.Register(new DummyControl("test/button")));
        }

        [Test]
        public void DisposeRegistration_Unregisters()
        {
            var registry = new DebugRegistry<IDebugControl>();
            var registration = registry.Register(new DummyControl("test/button"));

            registration.Dispose();

            Assert.That(registry.TryGet("test/button", out _), Is.False);
        }

        [Test]
        public void DisposeRegistration_AfterReregister_KeepsNewControl()
        {
            var registry = new DebugRegistry<IDebugControl>();
            var stale = registry.Register(new DummyControl("test/button"));
            stale.Dispose();
            var current = new DummyControl("test/button");
            using var registration = registry.Register(current);

            stale.Dispose();

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(current));
        }

        [Test]
        public void Items_AreSortedById()
        {
            var registry = new DebugRegistry<IDebugControl>();
            using var b = registry.Register(new DummyControl("test/b"));
            using var a = registry.Register(new DummyControl("test/a"));

            Assert.That(registry.Items[0].Id, Is.EqualTo("test/a"));
            Assert.That(registry.Items[1].Id, Is.EqualTo("test/b"));
        }

        [Test]
        public void Snapshot_SliderDefinition_CarriesRangeAndStep()
        {
            var control = new DummyControl("test/slider", new DebugControlSnapshot("test/slider", DebugControlKind.Slider, DebugControlOperations.SetValue, interactable: true, definition: new SliderDefinition(0, 1, 0.25)));

            var descriptor = control.CaptureSnapshot();

            var definition = descriptor.Definition as SliderDefinition;
            Assert.That(definition, Is.Not.Null);
            Assert.That(definition!.Min, Is.EqualTo(0d));
            Assert.That(definition.Max, Is.EqualTo(1d));
            Assert.That(definition.Step, Is.EqualTo(0.25d));
        }

        [Test]
        public void Snapshot_WithoutDefinition_IsNull()
        {
            var descriptor = new DummyControl("test/button").CaptureSnapshot();

            Assert.That(descriptor.Definition, Is.Null);
            Assert.That(descriptor.ValueKinds, Is.Empty);
            Assert.That(descriptor.Examples, Is.Empty);
        }

        [Test]
        public void Definition_SliderSerializesAsNestedObjectWithTypeDiscriminator()
        {
            var definition = new DebugControlSnapshot("test/slider", DebugControlKind.Slider, DebugControlOperations.SetValue, interactable: true, definition: new SliderDefinition(0, 1, 0.25));

            var json = JsonSerializer.Serialize(definition, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            StringAssert.Contains("\"definition\":{\"type\":\"slider\"", json.Replace(" ", ""));
            StringAssert.Contains("\"min\":0", json);
            StringAssert.Contains("\"step\":0.25", json);
        }

        [Test]
        public void Definition_SelectSerializesWithOptions()
        {
            var descriptor = new DebugControlSnapshot("test/select", DebugControlKind.Select, DebugControlOperations.SetValue, interactable: true, definition: new SelectDefinition(new[] { "a", "b" }));

            var json = JsonSerializer.Serialize(descriptor, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            StringAssert.Contains("\"type\":\"select\"", json);
            StringAssert.Contains("\"options\":[\"a\",\"b\"]", json.Replace(" ", ""));
        }

        [Test]
        public void SelectDefinition_NullOptions_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new SelectDefinition(null!));
        }

        [Test]
        public void SliderDefinition_NonFiniteMinOrMax_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderDefinition(double.NaN, 1));
            Assert.Catch<ArgumentException>(() => new SliderDefinition(0, double.PositiveInfinity));
            Assert.Catch<ArgumentException>(() => new SliderDefinition(double.NegativeInfinity, 1));
        }

        [Test]
        public void SliderDefinition_MinGreaterThanMax_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderDefinition(1, 0));
        }

        [Test]
        public void SliderDefinition_NonPositiveOrNonFiniteStep_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderDefinition(0, 1, 0));
            Assert.Catch<ArgumentException>(() => new SliderDefinition(0, 1, -0.25));
            Assert.Catch<ArgumentException>(() => new SliderDefinition(0, 1, double.NaN));
            Assert.Catch<ArgumentException>(() => new SliderDefinition(0, 1, double.PositiveInfinity));
        }

        [Test]
        public void SliderControl_InitialValueOutOfRange_Throws()
        {
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderDefinition(0, 1), 1.5));
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderDefinition(0, 1), -0.1));
        }

        [Test]
        public void SliderControl_NonFiniteInitialValue_Throws()
        {
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderDefinition(0, 1), double.NaN));
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderDefinition(0, 1), double.PositiveInfinity));
        }

        [Test]
        public void SelectDefinition_CopiesOptionsFromCaller()
        {
            var options = new List<string> { "a", "b" };
            var definition = new SelectDefinition(options);

            options.Add("c");
            options[0] = "z";

            Assert.That(definition.Options, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void Snapshot_CopiesValueKindsAndExamplesFromCaller()
        {
            var kinds = new List<string> { "number" };
            var examples = new List<JsonElement> { DebugControlValue.Of(1) };
            var descriptor = new DebugControlSnapshot("test/slider", DebugControlKind.Slider, DebugControlOperations.SetValue, interactable: true, valueKinds: kinds, examples: examples);

            kinds.Add("string");
            examples.Add(DebugControlValue.Of(2));

            Assert.That(descriptor.ValueKinds, Is.EqualTo(new[] { "number" }));
            Assert.That(descriptor.Examples.Count, Is.EqualTo(1));
        }

        [Test]
        public void Button_NotInteractable_InvokeFailsAndDoesNotRun()
        {
            var button = new TestButton(interactable: false);

            var result = button.TryInvoke();

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(button.InvokeCount, Is.EqualTo(0));
        }

        [Test]
        public void Dialog_NotInteractable_CloseFailsAndDoesNotRun()
        {
            var dialog = new TestDialog(interactable: false);

            var result = dialog.TryClose();

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(dialog.CloseCount, Is.EqualTo(0));
        }

        [Test]
        public void Slider_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1), interactable: false);

            var result = slider.TrySetValue(Parse("0.3"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void Toggle_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var toggle = new TestToggle(interactable: false);

            var result = toggle.TrySetValue(Parse("true"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(toggle.Value, Is.False);
        }

        [Test]
        public void Select_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var select = new TestSelect(interactable: false);

            var result = select.TrySetValue(Parse("\"b\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(select.Value, Is.EqualTo("a"));
        }

        [Test]
        public void Input_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var input = new TestInput(interactable: false);

            var result = input.TrySetValue(Parse("\"hello\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.NotInteractable));
            Assert.That(input.Value, Is.EqualTo(""));
        }

        [Test]
        public void SliderValue_WithinRangeWithoutStep_PassesThrough()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1));

            var result = slider.TrySetValue(Parse("0.3"));

            Assert.That(result.Success, Is.True);
            Assert.That(slider.Value, Is.EqualTo(0.3d));
        }

        [Test]
        public void SliderValue_SnapsToNearestStep()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.3")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.25d));
        }

        [Test]
        public void SliderValue_MidpointRoundsUp()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.375")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void SliderValue_SnapBeyondMax_ClampsToMax()
        {
            var slider = new TestSlider(new SliderDefinition(0, 0.9, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.9")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.9d));
        }

        [Test]
        public void SliderValue_OutOfRange_FailsWithInvalidValueCode()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            var result = slider.TrySetValue(Parse("1.5"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));
            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void SliderValue_NotANumber_FailsWithInvalidValueCode()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            var result = slider.TrySetValue(Parse("\"loud\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));
        }

        [Test]
        public void Slider_CaptureSnapshot_ExposesDefinitionAndValueKinds()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            var descriptor = slider.CaptureSnapshot();

            Assert.That(descriptor.Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(descriptor.Definition, Is.SameAs(slider.SliderDefinition));
            Assert.That(descriptor.ValueKinds, Is.EqualTo(new[] { "number" }));
            Assert.That(descriptor.Examples.Count, Is.EqualTo(2));
            Assert.That(descriptor.Examples[0].GetDouble(), Is.EqualTo(0d));
            Assert.That(descriptor.Examples[1].GetDouble(), Is.EqualTo(1d));
        }

        [Test]
        public void Snapshot_SerializesWithKindsDefinitionAndExamples()
        {
            var slider = new TestSlider(new SliderDefinition(0, 1, 0.25));

            var json = JsonSerializer.Serialize(slider.CaptureSnapshot(), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            StringAssert.Contains("\"valueKinds\":[\"number\"]", json.Replace(" ", ""));
            StringAssert.Contains("\"type\":\"slider\"", json);
            StringAssert.Contains("\"examples\":[0,1]", json.Replace(" ", ""));
        }

        [Test]
        public void Toggle_SetValue_AcceptsBoolAndRejectsOthers()
        {
            var toggle = new TestToggle();

            Assert.That(toggle.TrySetValue(Parse("true")).Success, Is.True);
            Assert.That(toggle.Value, Is.True);

            var rejected = toggle.TrySetValue(Parse("\"yes\""));
            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));
            Assert.That(toggle.Value, Is.True);

            Assert.That(toggle.CaptureSnapshot().ValueKinds, Is.EqualTo(new[] { "boolean" }));
        }

        [Test]
        public void Select_SetValue_AcceptsOptionAndRejectsOthers()
        {
            var select = new TestSelect();

            Assert.That(select.TrySetValue(Parse("\"b\"")).Success, Is.True);
            Assert.That(select.Value, Is.EqualTo("b"));

            var unknown = select.TrySetValue(Parse("\"c\""));
            Assert.That(unknown.Success, Is.False);
            Assert.That(unknown.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));

            var notString = select.TrySetValue(Parse("1"));
            Assert.That(notString.Success, Is.False);
            Assert.That(notString.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));

            var descriptor = select.CaptureSnapshot();
            Assert.That(descriptor.Definition, Is.SameAs(select.SelectDefinition));
            Assert.That(descriptor.Examples.Count, Is.EqualTo(2));
        }

        [Test]
        public void Input_SetValue_AcceptsStringAndScalarLiterals()
        {
            var input = new TestInput();

            Assert.That(input.TrySetValue(Parse("\"hello\"")).Success, Is.True);
            Assert.That(input.Value, Is.EqualTo("hello"));

            Assert.That(input.TrySetValue(Parse("123")).Success, Is.True);
            Assert.That(input.Value, Is.EqualTo("123"));

            var rejected = input.TrySetValue(Parse("{}"));
            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));
        }

        [Test]
        public void Button_Invoke_UsesOnInvoke_AndSetValueIsNotSupported()
        {
            var button = new TestButton();

            Assert.That(button.TryInvoke().Success, Is.True);
            Assert.That(button.InvokeCount, Is.EqualTo(1));

            var setValue = button.TrySetValue(Parse("1"));
            Assert.That(setValue.Success, Is.False);
            Assert.That(setValue.ErrorCode, Is.EqualTo(DebugControlResult.OperationNotSupported));

            Assert.That(button.CaptureSnapshot().ValueKinds, Is.Empty);
        }

        [Test]
        public void Dialog_Close_UsesOnClose_AndInvokeIsNotSupported()
        {
            var dialog = new TestDialog();

            Assert.That(dialog.TryClose().Success, Is.True);
            Assert.That(dialog.CloseCount, Is.EqualTo(1));

            var invoke = dialog.TryInvoke();
            Assert.That(invoke.Success, Is.False);
            Assert.That(invoke.ErrorCode, Is.EqualTo(DebugControlResult.OperationNotSupported));
        }

        [Test]
        public void Base_UnsupportedOperations_ReturnStructuredError()
        {
            var control = new DummyControl("test/button");

            var result = control.TryInvoke();

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(DebugControlResult.OperationNotSupported));
        }

        private static JsonElement Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        private sealed class DummyControl : DebugControlBase
        {
            private readonly DebugControlSnapshot _descriptor;

            public DummyControl(string id)
                : this(id, null) { }

            public DummyControl(string id, DebugControlSnapshot? descriptor)
                : base(id)
            {
                _descriptor = descriptor ?? new DebugControlSnapshot(id, DebugControlKind.Button, DebugControlOperations.Invoke, interactable: true);
            }

            public override DebugControlSnapshot CaptureSnapshot() => _descriptor;
        }

        private sealed class TestSlider : SliderControlBase
        {
            private readonly bool _interactable;

            public TestSlider(SliderDefinition definition, double initialValue = 0.5, bool interactable = true)
                : base("test/slider", definition, initialValue)
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;
        }

        private sealed class TestToggle : ToggleControlBase
        {
            private readonly bool _interactable;

            public TestToggle(bool interactable = true)
                : base("test/toggle")
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;
        }

        private sealed class TestSelect : SelectControlBase
        {
            private readonly bool _interactable;

            public TestSelect(bool interactable = true)
                : base("test/select", new SelectDefinition(new[] { "a", "b" }), "a")
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;
        }

        private sealed class TestInput : InputControlBase
        {
            private readonly bool _interactable;

            public TestInput(bool interactable = true)
                : base("test/input")
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;
        }

        private sealed class TestButton : ButtonControlBase
        {
            private readonly bool _interactable;

            public TestButton(bool interactable = true)
                : base("test/button")
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;

            public int InvokeCount { get; private set; }

            protected override DebugControlResult OnInvoke()
            {
                InvokeCount++;
                return DebugControlResult.Ok;
            }
        }

        private sealed class TestDialog : DialogControlBase
        {
            private readonly bool _interactable;

            public TestDialog(bool interactable = true)
                : base("test/dialog")
            {
                _interactable = interactable;
            }

            protected override bool Interactable => _interactable;

            public int CloseCount { get; private set; }

            protected override DebugControlResult OnClose()
            {
                CloseCount++;
                return DebugControlResult.Ok;
            }
        }
    }
}
