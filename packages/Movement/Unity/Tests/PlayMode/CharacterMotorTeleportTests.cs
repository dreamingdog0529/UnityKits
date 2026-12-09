using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorTeleportTests
    {
        private DotsPhysicsTestWorld _world;

        [SetUp]
        public void SetUp()
        {
            _world = new DotsPhysicsTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
            _world = null;
        }

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            return _world.CreateBox(position, size);
        }

        private GameObject CreatePlatform(Vector3 colliderCenter, Vector3 size)
        {
            return _world.CreateKinematicBox(Vector3.zero, size, colliderCenter, "Platform").gameObject;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            return _world.CreateMotor(position);
        }

        private CharacterMotor CreateConfiguredMotor(Vector3 position, System.Action<MotorSettings> configure)
        {
            var obj = new GameObject("Motor");
            _world.Track(obj);
            obj.transform.position = position;
            obj.SetActive(false);
            var motor = obj.AddComponent<CharacterMotor>();
            configure(motor.Settings);
            obj.SetActive(true);
            return motor;
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Teleport_OntoFloor_GroundsImmediately()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.False);

            motor.Teleport(new Vector3(0f, 1.1f, 0f));
            yield return new WaitForFixedUpdate();
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Teleport_WithRotation_SetsPositionAndYaw()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Teleport(new Vector3(5f, 1f, 2f), Quaternion.Euler(0f, 135f, 0f));
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Position.x, Is.EqualTo(5f).Within(0.05f));
            Assert.That(motor.Position.z, Is.EqualTo(2f).Within(0.05f));
            Assert.That(motor.Rotation.eulerAngles.y, Is.EqualTo(135f).Within(1f));
            Assert.That(motor.transform.eulerAngles.y, Is.EqualTo(135f).Within(1f));
        }

        [UnityTest]
        public IEnumerator Teleport_OffPlatform_NotCarriedAfterwards()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(2f, 0f, 0f);
            CreateBox(new Vector3(20f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Teleport(new Vector3(20f, 1.1f, 0f));
            yield return new WaitForFixedUpdate();
            var afterTeleport = motor.transform.position;

            yield return WaitSteps(20);
            Assert.That(Vector3.Distance(motor.transform.position, afterTeleport), Is.LessThan(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Teleport_MidAir_FallsFromNewPosition()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(-10f, 3f, 0f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.False);

            motor.Teleport(new Vector3(10f, 6f, 5f));
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.x, Is.EqualTo(10f).Within(0.1f));
            Assert.That(motor.transform.position.z, Is.EqualTo(5f).Within(0.1f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator SetPosition_KeepsVelocity()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 6f, 0f));
            yield return WaitSteps(10);
            Assert.That(motor.Velocity.y, Is.LessThan(-1f));

            motor.SetPosition(new Vector3(3f, 6f, 0f));
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Velocity.y, Is.LessThan(-1f));
            Assert.That(motor.transform.position.x, Is.EqualTo(3f).Within(0.1f));
        }

        [UnityTest]
        public IEnumerator SetRotation_FacesNewYaw()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetRotation(Quaternion.Euler(0f, 90f, 0f));
            yield return new WaitForFixedUpdate();

            Assert.That(motor.transform.eulerAngles.y, Is.EqualTo(90f).Within(1f));
        }

        [UnityTest]
        public IEnumerator SetVelocity_Upward_Rises()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetVelocity(new Vector3(0f, 5f, 0f));
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(4.9f));
            Assert.That(motor.IsGrounded, Is.False);

            yield return WaitSteps(10);
            Assert.That(motor.transform.position.y, Is.GreaterThan(1.3f));
        }

        [UnityTest]
        public IEnumerator Teleport_AfterSetVelocity_CancelsVelocity()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetVelocity(new Vector3(0f, 6f, 3f));
            motor.Teleport(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(10);

            Assert.That(motor.transform.position.x, Is.EqualTo(5f).Within(0.1f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.1f));
            Assert.That(motor.Velocity.y, Is.LessThanOrEqualTo(0f));
            var planarSpeed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(planarSpeed, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator Teleport_ThenSetVelocity_Launches()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Teleport(new Vector3(5f, 1f, 0f));
            motor.SetVelocity(new Vector3(0f, 6f, 0f));
            yield return WaitSteps(3);

            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(1.1f));
        }

        [UnityTest]
        public IEnumerator Teleport_ThenJump_Jumps()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Teleport(new Vector3(5f, 1f, 0f));
            motor.Jump();
            yield return WaitSteps(5);

            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.Velocity.y, Is.GreaterThan(0f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(1.1f));
        }

        [UnityTest]
        public IEnumerator Teleport_DoesNotEmitLanded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            var count = 0;
            Action<LandingInfo> onLanded = _ => count++;
            motor.Landed += onLanded;

            motor.Teleport(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(20);

            motor.Landed -= onLanded;
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(count, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Teleport_AfterJump_CancelsPendingJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            motor.Teleport(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(5);

            Assert.That(motor.transform.position.x, Is.EqualTo(5f).Within(0.1f));
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
        }

        [UnityTest]
        public IEnumerator SetVelocity_OneStepOverride_AndUpwardTreatsAsDeparture()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.BufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetVelocity(new Vector3(2f, 0f, 0f));
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.x, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.Velocity.y, Is.EqualTo(0f).Within(0.1f));
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(15);
            var planarSpeed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(planarSpeed, Is.LessThan(0.3f));
            Assert.That(motor.Velocity.y, Is.EqualTo(0f).Within(0.1f));
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetVelocity(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator Teleport_NearDynamicBodies_DoesNotImpartMomentum()
        {
            CreateBox(new Vector3(10f, -0.5f, 0f), new Vector3(40f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            var positions = new[]
            {
                new Vector3(5f, 0.5f, 0f),
                new Vector3(10f, 0.5f, 1.4f),
                new Vector3(10f, 1.5f, 1.4f),
                new Vector3(10f, 0.5f, -1.4f),
            };
            var bodies = new DotsDynamicBodyProxy[positions.Length];
            for (var i = 0; i < positions.Length; i++)
            {
                bodies[i] = _world.CreateDynamicBox(positions[i], Vector3.one, 1f);
            }

            yield return WaitSteps(20);
            var initialPositions = new Vector3[bodies.Length];
            for (var i = 0; i < bodies.Length; i++)
            {
                initialPositions[i] = bodies[i].Position;
            }

            motor.Teleport(new Vector3(20f, 1f, 0f));
            yield return WaitSteps(5);

            Assert.That(motor.Position.x, Is.EqualTo(20f).Within(0.1f));
            Assert.That(motor.IsGrounded, Is.True);
            for (var i = 0; i < bodies.Length; i++)
            {
                Assert.That(
                    bodies[i].LinearVelocity.magnitude,
                    Is.LessThan(0.05f),
                    $"Dynamic body {i} gained velocity during teleport."
                );
                Assert.That(
                    Vector3.Distance(bodies[i].Position, initialPositions[i]),
                    Is.LessThan(0.05f),
                    $"Dynamic body {i} moved during teleport."
                );
            }
        }

        [UnityTest]
        public IEnumerator SetPosition_NearDynamicBodies_DoesNotImpartMomentum()
        {
            CreateBox(new Vector3(10f, -0.5f, 0f), new Vector3(40f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            var positions = new[]
            {
                new Vector3(5f, 0.5f, 0f),
                new Vector3(10f, 0.5f, 1.4f),
                new Vector3(10f, 0.5f, -1.4f),
            };
            var bodies = new DotsDynamicBodyProxy[positions.Length];
            for (var i = 0; i < positions.Length; i++)
            {
                bodies[i] = _world.CreateDynamicBox(positions[i], Vector3.one, 1f);
            }

            yield return WaitSteps(20);
            var initialPositions = new Vector3[bodies.Length];
            for (var i = 0; i < bodies.Length; i++)
            {
                initialPositions[i] = bodies[i].Position;
            }

            motor.SetVelocity(new Vector3(3f, 0f, 0f));
            motor.SetPosition(new Vector3(20f, 1f, 0f));
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Velocity.x, Is.EqualTo(3f).Within(0.2f));
            yield return WaitSteps(4);

            for (var i = 0; i < bodies.Length; i++)
            {
                Assert.That(
                    bodies[i].LinearVelocity.magnitude,
                    Is.LessThan(0.05f),
                    $"Dynamic body {i} gained velocity during SetPosition."
                );
                Assert.That(
                    Vector3.Distance(bodies[i].Position, initialPositions[i]),
                    Is.LessThan(0.05f),
                    $"Dynamic body {i} moved during SetPosition."
                );
            }
        }

        [UnityTest]
        public IEnumerator Teleport_UpdatesTransformAndPresenceImmediately()
        {
            CreateBox(new Vector3(10f, -0.5f, 0f), new Vector3(40f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Teleport(new Vector3(20f, 1f, 0f));
            yield return new WaitForFixedUpdate();

            yield return null;
            Assert.That(motor.transform.position.x, Is.EqualTo(20f).Within(0.05f));
            Assert.That(motor.HasPresence, Is.True);
        }
    }
}
