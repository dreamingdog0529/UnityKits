using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugControlsTests
    {
        private static readonly JsonSerializerOptions _camelCaseOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        [Test]
        public void Control_NullOrEmptyId_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new DebugButton(null!, () => { }));
            Assert.Throws<ArgumentException>(() => new DebugButton("", () => { }));
            Assert.Throws<ArgumentException>(() => new DebugButton("   ", () => { }));
        }

        [Test]
        public void Control_LabelDefaultsToId_WhenOmitted()
        {
            var control = new DebugButton("dialog.close", () => { });

            Assert.That(control.Label, Is.EqualTo("dialog.close"));
            Assert.That(control.CaptureSnapshot().Label, Is.EqualTo("dialog.close"));
        }

        [Test]
        public void Button_Invoke_RunsCallbackAndIsolatesExceptions()
        {
            var count = 0;
            var button = new DebugButton("run", () => count++, label: "Run");

            var ok = button.Invoke();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(count, Is.EqualTo(1));

            var expectedException = new InvalidOperationException("boom");
            var failing = new DebugButton("fail", () => throw expectedException);
            var failed = failing.Invoke();

            Assert.That(failed.IsSuccess, Is.False);
            Assert.That(failed.Error, Is.EqualTo(DebugControlError.OperationFailed));
            Assert.That(failed.ErrorMessage, Is.EqualTo("boom"));
            Assert.That(failed.Exception, Is.SameAs(expectedException));
        }

        [Test]
        public void Button_NotInteractable_FailsAndDoesNotRun()
        {
            var count = 0;
            var interactable = false;
            var button = new DebugButton(
                "dialog.close",
                () => count++,
                label: "Close Dialog",
                isInteractable: () => interactable
            );

            var result = button.Invoke();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(DebugControlError.NotInteractable));
            Assert.That(count, Is.EqualTo(0));

            interactable = true;
            Assert.That(button.Invoke().IsSuccess, Is.True);
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Range_Validation_RejectsInvalidArguments()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(double.NaN, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(0, double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(double.NegativeInfinity, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(0, 1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(0, 1, -0.25));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(0, 1, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DebugRange(0, 1, double.PositiveInfinity));
        }

        [Test]
        public void Slider_SetValue_SnapsClampsAndValidates()
        {
            var current = 0.5;
            var freeSlider = new DebugSlider("free", 0, 1, () => current, v => current = v);
            Assert.That(freeSlider.SetValue(Parse("0.3")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.3d));

            var stepped = new DebugSlider("stepped", new DebugRange(0, 1, 0.25), () => current, v => current = v);
            Assert.That(stepped.SetValue(Parse("0.3")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.25d));

            Assert.That(stepped.SetValue(Parse("0.375")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.5d));

            var clampedValue = 0.0;
            var clamped = new DebugSlider("clamped", 0, 0.9, () => clampedValue, v => clampedValue = v, step: 0.25);
            Assert.That(clamped.SetValue(Parse("0.9")).IsSuccess, Is.True);
            Assert.That(clampedValue, Is.EqualTo(0.9d));

            var outOfRange = stepped.SetValue(Parse("1.5"));
            Assert.That(outOfRange.IsSuccess, Is.False);
            Assert.That(outOfRange.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(current, Is.EqualTo(0.5d));

            var nonNumber = stepped.SetValue(Parse("\"loud\""));
            Assert.That(nonNumber.IsSuccess, Is.False);
            Assert.That(nonNumber.Error, Is.EqualTo(DebugControlError.InvalidValue));

            var nanTyped = stepped.SetValue(double.NaN);
            Assert.That(nanTyped.IsSuccess, Is.False);
            Assert.That(nanTyped.Error, Is.EqualTo(DebugControlError.InvalidValue));
        }

        [Test]
        public void Slider_NotInteractable_KeepsValue()
        {
            var current = 0.5;
            var slider = new DebugSlider("s", 0, 1, () => current, v => current = v, isInteractable: () => false);

            var result = slider.SetValue(Parse("0.3"));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(DebugControlError.NotInteractable));
            Assert.That(current, Is.EqualTo(0.5d));
        }

        [Test]
        public void Toggle_SetValue_AcceptsBoolAndRejectsOthers()
        {
            var current = false;
            var toggle = new DebugToggle("t", () => current, v => current = v);

            Assert.That(toggle.SetValue(Parse("true")).IsSuccess, Is.True);
            Assert.That(current, Is.True);

            var rejected = toggle.SetValue(Parse("\"yes\""));
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(current, Is.True);

            var disabled = new DebugToggle("t2", () => current, v => current = v, isInteractable: () => false);
            var blocked = disabled.SetValue(Parse("false"));
            Assert.That(blocked.Error, Is.EqualTo(DebugControlError.NotInteractable));
            Assert.That(current, Is.True);
        }

        [Test]
        public void Select_OptionsValidationAndDefensiveCopy()
        {
            Assert.Throws<ArgumentNullException>(() => new DebugSelect("s", null!, () => "a", _ => { }));
            Assert.Throws<ArgumentException>(() => new DebugSelect("s", Array.Empty<string>(), () => "a", _ => { }));
            Assert.Throws<ArgumentException>(() =>
                new DebugSelect("s", new string[] { "a", null! }, () => "a", _ => { })
            );

            var options = new List<string> { "a", "b" };
            var current = "a";
            var select = new DebugSelect("s", options, () => current, v => current = v);

            options.Add("c");
            options[0] = "z";

            Assert.That(select.Options, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(select.SetValue(Parse("\"b\"")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo("b"));
            Assert.That(select.SetValue(Parse("\"c\"")).Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(select.SetValue(Parse("1")).Error, Is.EqualTo(DebugControlError.InvalidValue));
        }

        [Test]
        public void Input_SetValue_AcceptsStringAndScalarLiterals()
        {
            var current = string.Empty;
            var input = new DebugInput("in", () => current, v => current = v);

            Assert.That(input.SetValue(Parse("\"hello\"")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo("hello"));

            Assert.That(input.SetValue(Parse("123")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo("123"));

            Assert.That(input.SetValue(Parse("true")).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo("true"));

            var rejected = input.SetValue(Parse("{}"));
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.Error, Is.EqualTo(DebugControlError.InvalidValue));
        }

        [Test]
        public void ValueControl_SetterException_ReturnsOperationFailedWithException()
        {
            var expected = new InvalidOperationException("write failed");
            var toggle = new DebugToggle("t", () => false, _ => throw expected);

            var result = toggle.SetValue(true);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(DebugControlError.OperationFailed));
            Assert.That(result.ErrorMessage, Is.EqualTo("write failed"));
            Assert.That(result.Exception, Is.SameAs(expected));
        }

        [Test]
        public void CustomValueControl_OverridesWorkAndKindIsCustom()
        {
            var control = new IntValueControl("level", initialValue: 3);

            var snapshot = control.CaptureSnapshot();
            Assert.That(snapshot.Kind, Is.EqualTo(DebugControlKind.Custom));
            Assert.That(snapshot.CanInvoke, Is.False);
            Assert.That(snapshot.CanSetValue, Is.True);
            Assert.That(snapshot.Value!.Value.GetInt32(), Is.EqualTo(3));

            Assert.That(control.SetValue(Parse("10")).IsSuccess, Is.True);
            Assert.That(control.Value, Is.EqualTo(10));

            var negative = control.SetValue(Parse("-1"));
            Assert.That(negative.IsSuccess, Is.False);
            Assert.That(negative.Error, Is.EqualTo(DebugControlError.InvalidValue));

            var wrongType = control.SetValue(Parse("\"abc\""));
            Assert.That(wrongType.IsSuccess, Is.False);
            Assert.That(wrongType.Error, Is.EqualTo(DebugControlError.InvalidValue));
        }

        [Test]
        public void Snapshot_SerializesToExpectedCamelCaseJsonSchema()
        {
            var speed = 5.0;
            var slider = new DebugSlider("player.speed", 0, 20, () => speed, v => speed = v, step: 0.5, label: "Speed");

            var json = JsonSerializer.Serialize(slider.CaptureSnapshot(), _camelCaseOptions);

            StringAssert.Contains("\"id\":\"player.speed\"", json);
            StringAssert.Contains("\"label\":\"Speed\"", json);
            StringAssert.Contains("\"kind\":\"slider\"", json);
            StringAssert.Contains("\"isInteractable\":true", json);
            StringAssert.Contains("\"canInvoke\":false", json);
            StringAssert.Contains("\"canSetValue\":true", json);
            StringAssert.Contains("\"value\":5", json);
            StringAssert.Contains("\"range\":{\"min\":0,\"max\":20,\"step\":0.5}", json);
            Assert.That(json, Does.Not.Contain("\"options\""));
        }

        [Test]
        public void ControlResult_DefaultIsOk_FailRejectsNone_AndJsonOmitsException()
        {
            DebugControlResult defaultResult = default;
            Assert.That(defaultResult.IsSuccess, Is.True);
            Assert.That(defaultResult.Error, Is.EqualTo(DebugControlError.None));
            Assert.That(DebugControlResult.Ok.IsSuccess, Is.True);

            Assert.Throws<ArgumentOutOfRangeException>(() => DebugControlResult.Fail(DebugControlError.None, "bad"));

            var failed = DebugControlResult.Fail(
                DebugControlError.OperationFailed,
                "failed",
                new InvalidOperationException("inner")
            );
            var json = JsonSerializer.Serialize(failed, _camelCaseOptions);

            StringAssert.Contains("\"error\":\"operationFailed\"", json);
            StringAssert.Contains("\"isSuccess\":false", json);
            Assert.That(json, Does.Not.Contain("exception"));
            Assert.That(json, Does.Not.Contain("inner"));
        }

        private static JsonElement Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        private sealed class IntValueControl : DebugValueControl<int>
        {
            private int _value;

            public IntValueControl(string id, int initialValue)
                : base(id)
            {
                _value = initialValue;
            }

            protected override int GetValue() => _value;

            protected override void ApplyValue(int value) => _value = value;

            protected override DebugControlResult Validate(ref int value)
            {
                if (value < 0)
                    return DebugControlResult.Fail(DebugControlError.InvalidValue, "Value must be non-negative.");

                return DebugControlResult.Ok;
            }
        }
    }
}
