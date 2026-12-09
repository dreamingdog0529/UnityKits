using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Debug.Signals;

namespace UnityKits.Movement.Debug.Tests
{
    public sealed class MovementDebugExtensionsTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _created.Clear();
        }

        private CharacterMotor CreateMotor()
        {
            var obj = new GameObject("DebugTestMotor");
            _created.Add(obj);
            return obj.AddComponent<CharacterMotor>();
        }

        [Test]
        public void BindDebug_InvalidArguments_ThrowExpectedExceptions()
        {
            var motor = CreateMotor();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => ((CharacterMotor)null).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => motor.BindDebug(null));
            Assert.Throws<ArgumentException>(() => motor.BindDebug(hub, sectionName: ""));
            Assert.Throws<ArgumentException>(() => motor.BindDebug(hub, sectionName: "   "));
            Assert.Throws<ArgumentException>(() => motor.BindDebug(hub, controlPrefix: ""));
            Assert.Throws<ArgumentException>(() => motor.BindDebug(hub, controlPrefix: "   "));
        }

        [Test]
        public async Task BindDebug_SlidersAndToggle_UpdateMotorSettingsAndState()
        {
            var motor = CreateMotor();
            using var hub = SignalHost.Create().Build();

            using var registration = motor.BindDebug(hub, sectionName: "player.move", controlPrefix: "player");

            Assert.That((await hub.SetValueAsync("player.maxSpeed", 12.5)).IsSuccess, Is.True);
            Assert.That(motor.Settings.Locomotion.MaxSpeed, Is.EqualTo(12.5f).Within(0.001f));

            Assert.That((await hub.SetValueAsync("player.acceleration", 35.0)).IsSuccess, Is.True);
            Assert.That(motor.Settings.Locomotion.Acceleration, Is.EqualTo(35f).Within(0.001f));

            Assert.That((await hub.SetValueAsync("player.gravity", -15.5)).IsSuccess, Is.True);
            Assert.That(motor.Settings.Gravity, Is.EqualTo(-15.5f).Within(0.001f));

            Assert.That((await hub.SetValueAsync("player.slopeLimitDegrees", 90.0)).IsSuccess, Is.True);
            Assert.That(motor.Settings.SlopeLimitDegrees, Is.EqualTo(90f).Within(0.001f));

            Assert.That((await hub.SetValueAsync("player.groundConstraint", false)).IsSuccess, Is.True);
            Assert.That(motor.GroundConstraintEnabled, Is.False);

            Assert.That((await hub.SetValueAsync("player.groundConstraint", true)).IsSuccess, Is.True);
            Assert.That(motor.GroundConstraintEnabled, Is.True);
        }

        [Test]
        public async Task BindDebug_AfterMotorDestroyed_ControlsAreGuardedAndNotInteractable()
        {
            var motor = CreateMotor();
            using var hub = SignalHost.Create().Build();

            using var registration = motor.BindDebug(hub);

            UnityEngine.Object.DestroyImmediate(motor.gameObject);

            var sliderResult = await hub.SetValueAsync("movement.maxSpeed", 10.0);
            Assert.That(sliderResult.IsSuccess, Is.False);
            Assert.That(sliderResult.Result.ErrorCode, Is.EqualTo("NodeDisabled"));

            var toggleResult = await hub.SetValueAsync("movement.groundConstraint", false);
            Assert.That(toggleResult.IsSuccess, Is.False);
            Assert.That(toggleResult.Result.ErrorCode, Is.EqualTo("NodeDisabled"));

            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Nodes.Count, Is.EqualTo(5));
            foreach (var control in snapshot.Nodes)
            {
                Assert.That(control.IsEnabled, Is.False, $"Control '{control.Id}' should not be interactable.");
                Assert.That(control.Error, Is.Null, $"Control '{control.Id}' should not error: {control.Error}");
            }
        }

        [Test]
        public void CaptureSnapshot_AliveMotor_ReturnsExpectedJsonStructure()
        {
            var motor = CreateMotor();
            motor.transform.position = new Vector3(1.5f, 2.25f, -3.5f);
            motor.Settings.Locomotion.MaxSpeed = 8.5f;
            motor.Settings.Locomotion.Acceleration = 25f;
            motor.Settings.Gravity = -12f;
            motor.Settings.SlopeLimitDegrees = 55f;
            motor.GroundConstraintEnabled = false;

            using var hub = SignalHost.Create().Build();
            using var registration = motor.BindDebug(hub);

            hub.TryGetSection("movement", out var section);
            Assert.That(section, Is.Not.Null);
            Assert.That(section.IsError, Is.False);
            Assert.That(section.Data.HasValue, Is.True);

            var root = section.Data.Value;
            Assert.That(root.GetProperty("destroyed").GetBoolean(), Is.False);

            var pos = root.GetProperty("position");
            Assert.That(pos.GetProperty("x").GetSingle(), Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(pos.GetProperty("y").GetSingle(), Is.EqualTo(2.25f).Within(0.001f));
            Assert.That(pos.GetProperty("z").GetSingle(), Is.EqualTo(-3.5f).Within(0.001f));

            Assert.That(root.GetProperty("velocity").ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(root.GetProperty("kinematicVelocity").ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(root.GetProperty("dynamicVelocity").ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(root.GetProperty("speed").GetSingle(), Is.EqualTo(0f).Within(0.001f));
            Assert.That(root.GetProperty("horizontalSpeed").GetSingle(), Is.EqualTo(0f).Within(0.001f));
            Assert.That(root.GetProperty("isGrounded").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("wasGrounded").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("isCrouching").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("remainingJumps").GetInt32(), Is.EqualTo(motor.RemainingJumps));
            Assert.That(root.GetProperty("groundConstraintEnabled").GetBoolean(), Is.False);

            var ground = root.GetProperty("ground");
            Assert.That(ground.GetProperty("found").GetBoolean(), Is.False);
            Assert.That(ground.GetProperty("isWalkable").GetBoolean(), Is.False);
            Assert.That(ground.GetProperty("slopeDegrees").GetSingle(), Is.EqualTo(0f).Within(0.001f));
            Assert.That(ground.GetProperty("objectName").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(ground.GetProperty("normal").ValueKind, Is.EqualTo(JsonValueKind.Object));

            var settings = root.GetProperty("settings");
            Assert.That(settings.GetProperty("maxSpeed").GetSingle(), Is.EqualTo(8.5f).Within(0.001f));
            Assert.That(settings.GetProperty("acceleration").GetSingle(), Is.EqualTo(25f).Within(0.001f));
            Assert.That(settings.GetProperty("gravity").GetSingle(), Is.EqualTo(-12f).Within(0.001f));
            Assert.That(settings.GetProperty("slopeLimitDegrees").GetSingle(), Is.EqualTo(55f).Within(0.001f));
        }

        [Test]
        public void CaptureSnapshot_DestroyedMotor_ReturnsDestroyedTrue()
        {
            var motor = CreateMotor();
            using var hub = SignalHost.Create().Build();

            using var registration = motor.BindDebug(hub);
            UnityEngine.Object.DestroyImmediate(motor.gameObject);

            hub.TryGetSection("movement", out var section);
            Assert.That(section, Is.Not.Null);
            Assert.That(section.IsError, Is.False);
            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data.Value.GetProperty("destroyed").GetBoolean(), Is.True);
        }

        [Test]
        public async Task Dispose_UnregistersSectionAndAllControls()
        {
            var motor = CreateMotor();
            using var hub = SignalHost.Create().Build();

            var registration = motor.BindDebug(hub);
            Assert.That(hub.TryGetSection("movement", out _), Is.True);
            Assert.That(hub.CaptureSnapshot().Nodes.Count, Is.EqualTo(5));

            registration.Dispose();

            Assert.That(hub.TryGetSection("movement", out _), Is.False);
            Assert.That(hub.CaptureSnapshot().Nodes, Is.Empty);
            var result = await hub.SetValueAsync("movement.maxSpeed", 10.0);
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Result.ErrorCode, Is.EqualTo("NodeNotFound"));
        }
    }
}
