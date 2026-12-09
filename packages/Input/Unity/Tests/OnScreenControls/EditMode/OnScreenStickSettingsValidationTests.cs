using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Input.OnScreenControls.Tests
{
    public sealed class OnScreenStickSettingsValidationTests
    {
        [Test]
        public void Defaults_MatchSpecification()
        {
            var settings = new OnScreenStickSettings();

            Assert.AreEqual(OnScreenStickMode.Floating, settings.Mode);
            Assert.AreEqual(OnScreenStickAxis.Both, settings.Axis);
            Assert.AreEqual(50f, settings.MovementRange);
            Assert.AreEqual(0.1f, settings.DeadZone);
            Assert.IsTrue(settings.RemapDeadZone);
            Assert.AreEqual(1f, settings.Sensitivity);
            Assert.AreEqual(1f, settings.ResponseExponent);
            Assert.IsTrue(settings.ClampOriginToBounds);
        }

        [Test]
        public void Setters_SanitizeNonFiniteAndOutOfRangeValues()
        {
            var settings = new OnScreenStickSettings();

            settings.MovementRange = float.NaN;
            Assert.AreEqual(OnScreenStickSettings.DefaultMovementRange, settings.MovementRange);
            settings.MovementRange = float.PositiveInfinity;
            Assert.AreEqual(OnScreenStickSettings.DefaultMovementRange, settings.MovementRange);
            settings.MovementRange = -10f;
            Assert.AreEqual(OnScreenStickSettings.MinMovementRange, settings.MovementRange);
            settings.MovementRange = 0f;
            Assert.AreEqual(OnScreenStickSettings.MinMovementRange, settings.MovementRange);
            settings.MovementRange = OnScreenStickSettings.MaxMovementRange + 5000f;
            Assert.AreEqual(OnScreenStickSettings.MaxMovementRange, settings.MovementRange);

            settings.DeadZone = float.NaN;
            Assert.AreEqual(0f, settings.DeadZone);
            settings.DeadZone = float.NegativeInfinity;
            Assert.AreEqual(0f, settings.DeadZone);
            settings.DeadZone = -0.5f;
            Assert.AreEqual(OnScreenStickSettings.MinDeadZone, settings.DeadZone);
            settings.DeadZone = 1f;
            Assert.AreEqual(OnScreenStickSettings.MaxDeadZone, settings.DeadZone);
            settings.DeadZone = 2.5f;
            Assert.AreEqual(OnScreenStickSettings.MaxDeadZone, settings.DeadZone);

            settings.Sensitivity = float.NaN;
            Assert.AreEqual(OnScreenStickSettings.DefaultSensitivity, settings.Sensitivity);
            settings.Sensitivity = float.PositiveInfinity;
            Assert.AreEqual(OnScreenStickSettings.DefaultSensitivity, settings.Sensitivity);
            settings.Sensitivity = -1f;
            Assert.AreEqual(OnScreenStickSettings.MinSensitivity, settings.Sensitivity);
            settings.Sensitivity = 50f;
            Assert.AreEqual(OnScreenStickSettings.MaxSensitivity, settings.Sensitivity);

            settings.ResponseExponent = float.NaN;
            Assert.AreEqual(OnScreenStickSettings.DefaultResponseExponent, settings.ResponseExponent);
            settings.ResponseExponent = float.NegativeInfinity;
            Assert.AreEqual(OnScreenStickSettings.DefaultResponseExponent, settings.ResponseExponent);
            settings.ResponseExponent = 0f;
            Assert.AreEqual(OnScreenStickSettings.MinResponseExponent, settings.ResponseExponent);
            settings.ResponseExponent = 100f;
            Assert.AreEqual(OnScreenStickSettings.MaxResponseExponent, settings.ResponseExponent);
        }

        [Test]
        public void Validate_SanitizesCorruptedSerializedBackingFields()
        {
            var settings = new OnScreenStickSettings();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;

            typeof(OnScreenStickSettings).GetField("_movementRange", flags)!.SetValue(settings, -5f);
            typeof(OnScreenStickSettings).GetField("_deadZone", flags)!.SetValue(settings, 1.5f);
            typeof(OnScreenStickSettings).GetField("_sensitivity", flags)!.SetValue(settings, float.NaN);
            typeof(OnScreenStickSettings)
                .GetField("_responseExponent", flags)!
                .SetValue(settings, float.PositiveInfinity);

            settings.Validate();

            Assert.AreEqual(OnScreenStickSettings.MinMovementRange, settings.MovementRange);
            Assert.AreEqual(OnScreenStickSettings.MaxDeadZone, settings.DeadZone);
            Assert.AreEqual(OnScreenStickSettings.DefaultSensitivity, settings.Sensitivity);
            Assert.AreEqual(OnScreenStickSettings.DefaultResponseExponent, settings.ResponseExponent);
        }

        [Test]
        public void FromJson_InvokesOnAfterDeserializeAndSanitizesOutOfRangeFields()
        {
            const string json =
                "{\"_movementRange\":999999,\"_deadZone\":2.5,\"_sensitivity\":-3,\"_responseExponent\":99}";

            var settings = JsonUtility.FromJson<OnScreenStickSettings>(json);

            Assert.IsNotNull(settings);
            Assert.AreEqual(OnScreenStickSettings.MaxMovementRange, settings.MovementRange);
            Assert.AreEqual(OnScreenStickSettings.MaxDeadZone, settings.DeadZone);
            Assert.AreEqual(OnScreenStickSettings.MinSensitivity, settings.Sensitivity);
            Assert.AreEqual(OnScreenStickSettings.MaxResponseExponent, settings.ResponseExponent);
        }
    }
}
