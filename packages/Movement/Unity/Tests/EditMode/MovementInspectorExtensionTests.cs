using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Movement.Editor;

namespace UnityKits.Movement.Tests
{
    public sealed class MovementInspectorExtensionTests
    {
        private GameObject _gameObject;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("InspectorTestHost");
        }

        [TearDown]
        public void TearDown()
        {
            if (_gameObject != null)
            {
                Object.DestroyImmediate(_gameObject);
                _gameObject = null;
            }
        }

        [Test]
        public void MotorAuthoringEditor_BuildsGroupsVisibilityAndReset()
        {
            var authoring = _gameObject.AddComponent<MotorAuthoring>();
            authoring.ShapeType = MotorShapeType.Capsule;
            authoring.CrouchEnabled = true;
            authoring.LightweightCrowdMode = false;
            authoring.MaxSpeed = 99f;

            using var serializedObject = new SerializedObject(authoring);
            var root = MotorAuthoringEditor.Build(serializedObject, new Object[] { authoring });

            var foldoutTitles = root.Query<Foldout>().ToList().Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("形状"));
            Assert.That(foldoutTitles, Does.Contain("移動"));
            Assert.That(foldoutTitles, Does.Contain("物理"));
            Assert.That(foldoutTitles, Does.Contain("ECS・群衆"));

            var radiusField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == nameof(MotorAuthoring.Radius));
            var boxSizeField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == nameof(MotorAuthoring.BoxSize));
            var crouchHeightField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == nameof(MotorAuthoring.CrouchHeight));
            var dynamicBodyField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == nameof(MotorAuthoring.SimulateDynamicBody));

            Assert.That(radiusField, Is.Not.Null);
            Assert.That(boxSizeField, Is.Not.Null);
            Assert.That(crouchHeightField, Is.Not.Null);
            Assert.That(dynamicBodyField, Is.Not.Null);

            Assert.That(radiusField.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(boxSizeField.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(crouchHeightField.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(dynamicBodyField.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            authoring.ShapeType = MotorShapeType.Box;
            authoring.CrouchEnabled = false;
            authoring.LightweightCrowdMode = true;
            serializedObject.Update();
            var rootBox = MotorAuthoringEditor.Build(serializedObject, new Object[] { authoring });
            Assert.That(
                rootBox
                    .Query<PropertyField>()
                    .ToList()
                    .First(f => f.bindingPath == nameof(MotorAuthoring.Radius))
                    .style.display.value,
                Is.EqualTo(DisplayStyle.None)
            );
            Assert.That(
                rootBox
                    .Query<PropertyField>()
                    .ToList()
                    .First(f => f.bindingPath == nameof(MotorAuthoring.BoxSize))
                    .style.display.value,
                Is.EqualTo(DisplayStyle.Flex)
            );
            Assert.That(
                rootBox
                    .Query<PropertyField>()
                    .ToList()
                    .First(f => f.bindingPath == nameof(MotorAuthoring.CrouchHeight))
                    .style.display.value,
                Is.EqualTo(DisplayStyle.None)
            );
            Assert.That(
                rootBox
                    .Query<PropertyField>()
                    .ToList()
                    .First(f => f.bindingPath == nameof(MotorAuthoring.SimulateDynamicBody))
                    .style.display.value,
                Is.EqualTo(DisplayStyle.None)
            );

            var resetButton = root.Query<Button>().ToList().FirstOrDefault(b => b.text == "既定値に戻す");
            Assert.That(resetButton, Is.Not.Null);

            MotorAuthoringEditor.ResetToDefaults(serializedObject, new Object[] { authoring });
            Assert.That(authoring.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(authoring.ShapeType, Is.EqualTo(MotorShapeType.Capsule));
        }

        [Test]
        public void CharacterMotorEditor_BuildsGroupsConditionalVisibilityAndReset()
        {
            var motor = _gameObject.AddComponent<CharacterMotor>();
            motor.Settings.Locomotion.MaxSpeed = 25f;
            motor.Settings.Jump.MaxJumps = 0;
            motor.Settings.Crouch.Enabled = false;

            using var serializedObject = new SerializedObject(motor);
            var root = CharacterMotorEditor.Build(serializedObject, new Object[] { motor });

            var foldoutTitles = root.Query<Foldout>().ToList().Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("設定"));
            Assert.That(foldoutTitles, Does.Contain("アビリティ"));
            Assert.That(foldoutTitles, Does.Contain("体格"));
            Assert.That(foldoutTitles, Does.Contain("物理"));
            Assert.That(foldoutTitles, Does.Contain("衝突"));
            Assert.That(foldoutTitles, Does.Contain("サブ設定"));

            var buttons = root.Query<Button>().ToList().Select(b => b.text).ToArray();
            Assert.That(buttons, Does.Contain("設定を検証"));
            Assert.That(buttons, Does.Contain("設定を既定値に戻す"));

            var jumpImpulseField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == "_settings._jump._impulse");
            var crouchHeightField = root.Query<PropertyField>()
                .ToList()
                .FirstOrDefault(f => f.bindingPath == "_settings._crouch._height");
            Assert.That(jumpImpulseField, Is.Not.Null);
            Assert.That(crouchHeightField, Is.Not.Null);
            Assert.That(jumpImpulseField.parent.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(crouchHeightField.parent.style.display.value, Is.EqualTo(DisplayStyle.None));

            CharacterMotorEditor.ResetSettings(serializedObject, new Object[] { motor });
            var defaults = new MotorSettings();
            Assert.That(motor.Settings.Locomotion.MaxSpeed, Is.EqualTo(defaults.Locomotion.MaxSpeed).Within(1e-4f));
            Assert.That(motor.Settings.Jump.MaxJumps, Is.EqualTo(defaults.Jump.MaxJumps));
            Assert.That(motor.Settings.Crouch.Enabled, Is.EqualTo(defaults.Crouch.Enabled));

            var rootReset = CharacterMotorEditor.Build(serializedObject, new Object[] { motor });
            var jumpImpulseReset = rootReset
                .Query<PropertyField>()
                .ToList()
                .First(f => f.bindingPath == "_settings._jump._impulse");
            var crouchHeightReset = rootReset
                .Query<PropertyField>()
                .ToList()
                .First(f => f.bindingPath == "_settings._crouch._height");
            Assert.That(jumpImpulseReset.parent.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(crouchHeightReset.parent.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void SlopeLimitAndRootMotionDriverEditors_BuildGroupsAndActions()
        {
            var slope = _gameObject.AddComponent<SlopeLimitOverride>();
            slope.SlopeLimitDegrees = 15f;
            using (var slopeSo = new SerializedObject(slope))
            {
                var slopeRoot = SlopeLimitOverrideEditor.Build(slopeSo, new Object[] { slope });
                Assert.That(slopeRoot.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("坂制限"));
                Assert.That(slopeRoot.Query<Button>().ToList().Select(b => b.text), Does.Contain("既定値に戻す"));

                SlopeLimitOverrideEditor.ResetSlopeLimit(slopeSo, new Object[] { slope });
                Assert.That(slope.SlopeLimitDegrees, Is.EqualTo(50f).Within(1e-4f));
            }

            var motor = _gameObject.AddComponent<CharacterMotor>();
            var driver = _gameObject.AddComponent<RootMotionDriver>();
            using (var driverSo = new SerializedObject(driver))
            {
                var driverRoot = RootMotionDriverEditor.Build(driverSo, new Object[] { driver });
                Assert.That(driverRoot.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("参照"));
                Assert.That(
                    driverRoot.Query<Button>().ToList().Select(b => b.text),
                    Does.Contain("同一オブジェクトから自動取得")
                );

                RootMotionDriverEditor.AutoBindComponents(driverSo, new Object[] { driver });
                Assert.That(driver.Motor, Is.SameAs(motor));
            }
        }
    }
}
