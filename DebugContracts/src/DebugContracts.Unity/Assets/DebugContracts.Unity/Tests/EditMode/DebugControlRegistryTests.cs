#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace DebugContracts.Tests
{
    public sealed class DebugControlRegistryTests
    {
        [Test]
        public void Register_ThenTryGet_ReturnsSameControl()
        {
            var registry = new DebugControlRegistry();
            var control = new DummyControl("test/button");

            using var registration = registry.Register(control);

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(control));
        }

        [Test]
        public void Register_DuplicateId_Throws()
        {
            var registry = new DebugControlRegistry();
            using var first = registry.Register(new DummyControl("test/button"));

            Assert.Throws<InvalidOperationException>(() =>
                registry.Register(new DummyControl("test/button"))
            );
        }

        [Test]
        public void DisposeRegistration_Unregisters()
        {
            var registry = new DebugControlRegistry();
            var registration = registry.Register(new DummyControl("test/button"));

            registration.Dispose();

            Assert.That(registry.TryGet("test/button", out _), Is.False);
        }

        [Test]
        public void DisposeRegistration_AfterReregister_KeepsNewControl()
        {
            var registry = new DebugControlRegistry();
            var stale = registry.Register(new DummyControl("test/button"));
            stale.Dispose();
            var current = new DummyControl("test/button");
            using var registration = registry.Register(current);

            stale.Dispose();

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(current));
        }

        [Test]
        public void Controls_AreSortedById()
        {
            var registry = new DebugControlRegistry();
            using var b = registry.Register(new DummyControl("test/b"));
            using var a = registry.Register(new DummyControl("test/a"));

            Assert.That(registry.Controls[0].Id, Is.EqualTo("test/a"));
            Assert.That(registry.Controls[1].Id, Is.EqualTo("test/b"));
        }

        [Test]
        public void Descriptor_SliderSpec_CarriesRangeAndStep()
        {
            var control = new DummyControl(
                "test/slider",
                new DebugControlDescriptor(
                    "test/slider",
                    DebugControlKind.Slider,
                    DebugControlOperations.SetValue,
                    interactable: true,
                    spec: new SliderSpec(0, 1, 0.25)
                )
            );

            var descriptor = control.Describe();

            var spec = descriptor.Spec as SliderSpec;
            Assert.That(spec, Is.Not.Null);
            Assert.That(spec!.Min, Is.EqualTo(0d));
            Assert.That(spec.Max, Is.EqualTo(1d));
            Assert.That(spec.Step, Is.EqualTo(0.25d));
        }

        [Test]
        public void Descriptor_WithoutSpec_IsNull()
        {
            var descriptor = new DummyControl("test/button").Describe();

            Assert.That(descriptor.Spec, Is.Null);
            Assert.That(descriptor.ValueFormat, Is.Null);
        }

        [Test]
        public void Spec_SliderSerializesAsNestedObjectWithTypeDiscriminator()
        {
            var spec = new DebugControlDescriptor(
                "test/slider",
                DebugControlKind.Slider,
                DebugControlOperations.SetValue,
                interactable: true,
                spec: new SliderSpec(0, 1, 0.25)
            );

            var json = JsonSerializer.Serialize(
                spec,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
            );

            StringAssert.Contains("\"spec\":{\"type\":\"slider\"", json.Replace(" ", ""));
            StringAssert.Contains("\"min\":0", json);
            StringAssert.Contains("\"step\":0.25", json);
        }

        [Test]
        public void Spec_SelectSerializesWithOptions()
        {
            var descriptor = new DebugControlDescriptor(
                "test/select",
                DebugControlKind.Select,
                DebugControlOperations.SetValue,
                interactable: true,
                spec: new SelectSpec(new[] { "a", "b" })
            );

            var json = JsonSerializer.Serialize(
                descriptor,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
            );

            StringAssert.Contains("\"type\":\"select\"", json);
            StringAssert.Contains("\"options\":[\"a\",\"b\"]", json.Replace(" ", ""));
        }

        [Test]
        public void SelectSpec_NullOptions_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new SelectSpec(null!));
        }

        [Test]
        public void SliderSpec_NonFiniteMinOrMax_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderSpec(double.NaN, 1));
            Assert.Catch<ArgumentException>(() => new SliderSpec(0, double.PositiveInfinity));
            Assert.Catch<ArgumentException>(() => new SliderSpec(double.NegativeInfinity, 1));
        }

        [Test]
        public void SliderSpec_MinGreaterThanMax_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderSpec(1, 0));
        }

        [Test]
        public void SliderSpec_NonPositiveOrNonFiniteStep_Throws()
        {
            Assert.Catch<ArgumentException>(() => new SliderSpec(0, 1, 0));
            Assert.Catch<ArgumentException>(() => new SliderSpec(0, 1, -0.25));
            Assert.Catch<ArgumentException>(() => new SliderSpec(0, 1, double.NaN));
            Assert.Catch<ArgumentException>(() => new SliderSpec(0, 1, double.PositiveInfinity));
        }

        [Test]
        public void SliderControl_InitialValueOutOfRange_Throws()
        {
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderSpec(0, 1), 1.5));
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderSpec(0, 1), -0.1));
        }

        [Test]
        public void SliderControl_NonFiniteInitialValue_Throws()
        {
            Assert.Catch<ArgumentException>(() => new TestSlider(new SliderSpec(0, 1), double.NaN));
            Assert.Catch<ArgumentException>(() =>
                new TestSlider(new SliderSpec(0, 1), double.PositiveInfinity)
            );
        }

        [Test]
        public void SelectSpec_CopiesOptionsFromCaller()
        {
            var options = new List<string> { "a", "b" };
            var spec = new SelectSpec(options);

            options.Add("c");
            options[0] = "z";

            Assert.That(spec.Options, Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void ValueFormat_CopiesListsFromCaller()
        {
            var kinds = new List<string> { "number" };
            var examples = new List<JsonElement> { DebugControlValue.Of(1) };
            var format = new DebugControlValueFormat(kinds, examples);

            kinds.Add("string");
            examples.Add(DebugControlValue.Of(2));

            Assert.That(format.ValueKinds, Is.EqualTo(new[] { "number" }));
            Assert.That(format.Examples.Count, Is.EqualTo(1));
        }

        [Test]
        public void Button_NotInteractable_InvokeFailsAndDoesNotRun()
        {
            var button = new TestButton(interactable: false);

            var result = button.TryInvoke();

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(button.InvokeCount, Is.EqualTo(0));
        }

        [Test]
        public void Dialog_NotInteractable_CloseFailsAndDoesNotRun()
        {
            var dialog = new TestDialog(interactable: false);

            var result = dialog.TryClose();

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(dialog.CloseCount, Is.EqualTo(0));
        }

        [Test]
        public void Slider_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var slider = new TestSlider(new SliderSpec(0, 1), interactable: false);

            var result = slider.TrySetValue(Parse("0.3"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void Toggle_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var toggle = new TestToggle(interactable: false);

            var result = toggle.TrySetValue(Parse("true"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(toggle.Value, Is.False);
        }

        [Test]
        public void Select_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var select = new TestSelect(interactable: false);

            var result = select.TrySetValue(Parse("\"b\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(select.Value, Is.EqualTo("a"));
        }

        [Test]
        public void Input_NotInteractable_SetValueFailsAndKeepsValue()
        {
            var input = new TestInput(interactable: false);

            var result = input.TrySetValue(Parse("\"hello\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.NotInteractable));
            Assert.That(input.Value, Is.EqualTo(""));
        }

        [Test]
        public void SliderValue_WithinRangeWithoutStep_PassesThrough()
        {
            var slider = new TestSlider(new SliderSpec(0, 1));

            var result = slider.TrySetValue(Parse("0.3"));

            Assert.That(result.Success, Is.True);
            Assert.That(slider.Value, Is.EqualTo(0.3d));
        }

        [Test]
        public void SliderValue_SnapsToNearestStep()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.3")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.25d));
        }

        [Test]
        public void SliderValue_MidpointRoundsUp()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.375")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void SliderValue_SnapBeyondMax_ClampsToMax()
        {
            var slider = new TestSlider(new SliderSpec(0, 0.9, 0.25));

            Assert.That(slider.TrySetValue(Parse("0.9")).Success, Is.True);

            Assert.That(slider.Value, Is.EqualTo(0.9d));
        }

        [Test]
        public void SliderValue_OutOfRange_FailsWithInvalidValueCode()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            var result = slider.TrySetValue(Parse("1.5"));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));
            Assert.That(slider.Value, Is.EqualTo(0.5d));
        }

        [Test]
        public void SliderValue_NotANumber_FailsWithInvalidValueCode()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            var result = slider.TrySetValue(Parse("\"loud\""));

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));
        }

        [Test]
        public void Slider_Describe_ExposesSpecAndValueFormat()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            var descriptor = slider.Describe();

            Assert.That(descriptor.Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(descriptor.Spec, Is.SameAs(slider.SliderSpec));
            var format = descriptor.ValueFormat;
            Assert.That(format, Is.Not.Null);
            Assert.That(format!.ValueKinds, Is.EqualTo(new[] { "number" }));
            Assert.That(format.Constraints, Is.SameAs(slider.SliderSpec));
            Assert.That(format.Examples.Count, Is.EqualTo(2));
            Assert.That(format.Examples[0].GetDouble(), Is.EqualTo(0d));
            Assert.That(format.Examples[1].GetDouble(), Is.EqualTo(1d));
        }

        [Test]
        public void ValueFormat_SerializesWithKindsConstraintsAndExamples()
        {
            var slider = new TestSlider(new SliderSpec(0, 1, 0.25));

            var json = JsonSerializer.Serialize(
                slider.Describe(),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
            );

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
            Assert.That(rejected.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));
            Assert.That(toggle.Value, Is.True);

            var format = toggle.Describe().ValueFormat;
            Assert.That(format, Is.Not.Null);
            Assert.That(format!.ValueKinds, Is.EqualTo(new[] { "boolean" }));
        }

        [Test]
        public void Select_SetValue_AcceptsOptionAndRejectsOthers()
        {
            var select = new TestSelect();

            Assert.That(select.TrySetValue(Parse("\"b\"")).Success, Is.True);
            Assert.That(select.Value, Is.EqualTo("b"));

            var unknown = select.TrySetValue(Parse("\"c\""));
            Assert.That(unknown.Success, Is.False);
            Assert.That(unknown.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));

            var notString = select.TrySetValue(Parse("1"));
            Assert.That(notString.Success, Is.False);
            Assert.That(notString.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));

            var format = select.Describe().ValueFormat;
            Assert.That(format, Is.Not.Null);
            Assert.That(format!.Constraints, Is.SameAs(select.SelectSpec));
            Assert.That(format.Examples.Count, Is.EqualTo(2));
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
            Assert.That(rejected.Error!.Code, Is.EqualTo(DebugControlErrorCodes.InvalidValue));
        }

        [Test]
        public void Button_Invoke_UsesOnInvoke_AndSetValueIsNotSupported()
        {
            var button = new TestButton();

            Assert.That(button.TryInvoke().Success, Is.True);
            Assert.That(button.InvokeCount, Is.EqualTo(1));

            var setValue = button.TrySetValue(Parse("1"));
            Assert.That(setValue.Success, Is.False);
            Assert.That(
                setValue.Error!.Code,
                Is.EqualTo(DebugControlErrorCodes.OperationNotSupported)
            );

            Assert.That(button.Describe().ValueFormat, Is.Null);
        }

        [Test]
        public void Dialog_Close_UsesOnClose_AndInvokeIsNotSupported()
        {
            var dialog = new TestDialog();

            Assert.That(dialog.TryClose().Success, Is.True);
            Assert.That(dialog.CloseCount, Is.EqualTo(1));

            var invoke = dialog.TryInvoke();
            Assert.That(invoke.Success, Is.False);
            Assert.That(
                invoke.Error!.Code,
                Is.EqualTo(DebugControlErrorCodes.OperationNotSupported)
            );
        }

        [Test]
        public void Base_UnsupportedOperations_ReturnStructuredError()
        {
            var control = new DummyControl("test/button");

            var result = control.TryInvoke();

            Assert.That(result.Success, Is.False);
            Assert.That(
                result.Error!.Code,
                Is.EqualTo(DebugControlErrorCodes.OperationNotSupported)
            );
        }

        private static JsonElement Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        private sealed class DummyControl : DebugControlBase
        {
            private readonly DebugControlDescriptor _descriptor;

            public DummyControl(string id)
                : this(id, null) { }

            public DummyControl(string id, DebugControlDescriptor? descriptor)
                : base(id)
            {
                _descriptor = descriptor
                    ?? new DebugControlDescriptor(
                        id,
                        DebugControlKind.Button,
                        DebugControlOperations.Invoke,
                        interactable: true
                    );
            }

            public override DebugControlDescriptor Describe() => _descriptor;
        }

        private sealed class TestSlider : SliderControlBase
        {
            private readonly bool _interactable;

            public TestSlider(SliderSpec spec, double initialValue = 0.5, bool interactable = true)
                : base("test/slider", spec, initialValue)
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
                : base("test/select", new SelectSpec(new[] { "a", "b" }), "a")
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
