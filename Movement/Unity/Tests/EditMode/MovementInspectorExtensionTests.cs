using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Movement.Core;
using UnityKits.Movement.Editor;
using UnityKits.Movement.Inspector;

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
                UnityEngine.Object.DestroyImmediate(_gameObject);
                _gameObject = null;
            }
        }

        [Test]
        public void ReadOnlyAndButtonMode_EvaluateExpectedStates()
        {
            var alwaysReadOnly = new InspectorReadOnlyAttribute();
            var playModeOnlyReadOnly = new InspectorReadOnlyAttribute { PlayModeOnly = true };

            Assert.That(InspectorConditionEvaluator.IsReadOnly(alwaysReadOnly, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(alwaysReadOnly, isPlaying: true), Is.True);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(playModeOnlyReadOnly, isPlaying: false), Is.False);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(playModeOnlyReadOnly, isPlaying: true), Is.True);

            var alwaysBtn = new InspectorButtonAttribute("Run");
            var editOnlyBtn = new InspectorButtonAttribute("Edit") { Mode = InspectorButtonMode.EditModeOnly };
            var playOnlyBtn = new InspectorButtonAttribute("Play") { Mode = InspectorButtonMode.PlayModeOnly };

            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(alwaysBtn, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(alwaysBtn, isPlaying: true), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(editOnlyBtn, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(editOnlyBtn, isPlaying: true), Is.False);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(playOnlyBtn, isPlaying: false), Is.False);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(playOnlyBtn, isPlaying: true), Is.True);
        }

        [Test]
        public void MotorAuthoring_ConditionalVisibility_MatchesShapeAndCrowdMode()
        {
            var authoring = _gameObject.AddComponent<MotorAuthoring>();
            using var serializedObject = new SerializedObject(authoring);

            var radiusAttr = typeof(MotorAuthoring)
                .GetField(nameof(MotorAuthoring.Radius))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var boxSizeAttr = typeof(MotorAuthoring)
                .GetField(nameof(MotorAuthoring.BoxSize))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var crouchHeightAttr = typeof(MotorAuthoring)
                .GetField(nameof(MotorAuthoring.CrouchHeight))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var dynamicBodyAttr = typeof(MotorAuthoring)
                .GetField(nameof(MotorAuthoring.SimulateDynamicBody))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            authoring.ShapeType = MotorShapeType.Capsule;
            authoring.CrouchEnabled = true;
            authoring.LightweightCrowdMode = false;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, radiusAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, boxSizeAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, crouchHeightAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, dynamicBodyAttr), Is.True);

            authoring.ShapeType = MotorShapeType.Box;
            authoring.CrouchEnabled = false;
            authoring.LightweightCrowdMode = true;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, radiusAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, boxSizeAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, crouchHeightAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(authoring, dynamicBodyAttr), Is.False);
        }

        [Test]
        public void MotorSettings_NestedConditionalVisibility_EvaluatesSiblingMembers()
        {
            var motor = _gameObject.AddComponent<CharacterMotor>();
            using var serializedObject = new SerializedObject(motor);

            var crouchHeightProp = serializedObject.FindProperty("_settings._crouch._height");
            var crouchHeightAttr = typeof(CrouchSettings)
                .GetField("_height", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            motor.Settings.Crouch.Enabled = true;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(crouchHeightProp, crouchHeightAttr), Is.True);

            motor.Settings.Crouch.Enabled = false;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(crouchHeightProp, crouchHeightAttr), Is.False);

            var jumpImpulseProp = serializedObject.FindProperty("_settings._jump._impulse");
            var jumpImpulseAttr = typeof(JumpSettings)
                .GetField("_impulse", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            motor.Settings.Jump.MaxJumps = 2;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(jumpImpulseProp, jumpImpulseAttr), Is.True);

            motor.Settings.Jump.MaxJumps = 0;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(jumpImpulseProp, jumpImpulseAttr), Is.False);
        }

        [Test]
        public void MovementInspectorBuilder_BuildsGroupsAndButtons_ForMotorAuthoring()
        {
            var authoring = _gameObject.AddComponent<MotorAuthoring>();
            authoring.MaxSpeed = 99f;

            using var serializedObject = new SerializedObject(authoring);
            var root = MovementInspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { authoring });

            var foldoutTitles = root.Query<Foldout>().ToList().Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("形状"));
            Assert.That(foldoutTitles, Does.Contain("移動"));
            Assert.That(foldoutTitles, Does.Contain("物理"));
            Assert.That(foldoutTitles, Does.Contain("ECS・群衆"));

            var resetButton = root.Query<Button>().ToList().FirstOrDefault(b => b.text == "既定値に戻す");
            Assert.That(resetButton, Is.Not.Null);

            var resetMethod = typeof(MotorAuthoring).GetMethod(
                "ResetToDefaults",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            InspectorConditionEvaluator.InvokeButton(resetMethod, new UnityEngine.Object[] { authoring }, "Reset");
            Assert.That(authoring.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void MovementInspectorBuilder_BuildsGroupsAndButtons_ForCharacterMotor()
        {
            var motor = _gameObject.AddComponent<CharacterMotor>();
            motor.Settings.Locomotion.MaxSpeed = 25f;

            using var serializedObject = new SerializedObject(motor);
            var root = MovementInspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { motor });

            var foldoutTitles = root.Query<Foldout>().ToList().Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("設定"));
            Assert.That(foldoutTitles, Does.Contain("アビリティ"));
            Assert.That(foldoutTitles, Does.Contain("体格"));
            Assert.That(foldoutTitles, Does.Contain("物理"));

            var buttons = root.Query<Button>().ToList().Select(b => b.text).ToArray();
            Assert.That(buttons, Does.Contain("設定を検証"));
            Assert.That(buttons, Does.Contain("設定を既定値に戻す"));

            var resetMethod = typeof(CharacterMotor).GetMethod(
                "ResetSettingsToDefault",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            InspectorConditionEvaluator.InvokeButton(resetMethod, new UnityEngine.Object[] { motor }, "Reset");
            Assert.That(motor.Settings.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void MovementInspectorBuilder_BuildsGroupsAndButtons_ForSlopeLimitAndRootMotionDriver()
        {
            var slope = _gameObject.AddComponent<SlopeLimitOverride>();
            slope.SlopeLimitDegrees = 15f;
            using (var slopeSo = new SerializedObject(slope))
            {
                var slopeRoot = MovementInspectorBuilder.Build(slopeSo, new UnityEngine.Object[] { slope });
                Assert.That(slopeRoot.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("坂制限"));
                Assert.That(slopeRoot.Query<Button>().ToList().Select(b => b.text), Does.Contain("既定値に戻す"));
            }

            var motor = _gameObject.AddComponent<CharacterMotor>();
            var driver = _gameObject.AddComponent<RootMotionDriver>();
            using (var driverSo = new SerializedObject(driver))
            {
                var driverRoot = MovementInspectorBuilder.Build(driverSo, new UnityEngine.Object[] { driver });
                Assert.That(driverRoot.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("参照"));
                Assert.That(
                    driverRoot.Query<Button>().ToList().Select(b => b.text),
                    Does.Contain("同一オブジェクトから自動取得")
                );
            }

            var bindMethod = typeof(RootMotionDriver).GetMethod(
                "AutoBindComponents",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            InspectorConditionEvaluator.InvokeButton(bindMethod, new UnityEngine.Object[] { driver }, "AutoBind");
            Assert.That(driver.Motor, Is.SameAs(motor));
        }
    }
}
