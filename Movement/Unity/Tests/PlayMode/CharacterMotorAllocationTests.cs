using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorAllocationTests
    {
        private DotsPhysicsTestWorld _world;

        private sealed class PassiveAbility : MovementAbility
        {
            public int BeforeCount;
            public int AfterCount;

            public override void OnBeforeStep(in AbilityContext context) => BeforeCount++;

            public override void OnAfterStep(in AbilityContext context) => AfterCount++;
        }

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

        private CharacterMotor CreateMotorOnFloor()
        {
            _world.CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(1000f, 1f, 1000f), name: "Floor");

            var obj = new GameObject("AllocTestMotor");
            _world.Track(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            return obj.AddComponent<CharacterMotor>();
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator SteadyStateStep_WithoutAbilities_DoesNotAllocate()
        {
            var motor = CreateMotorOnFloor();
            motor.Move(Vector2.up);
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);

            const int iterations = 2000;
            GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                motor.Step(0.02f);
            }

            var allocatedPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            Assert.That(allocatedPerStep, Is.LessThan(1.0), $"allocated per step: {allocatedPerStep:F4} bytes");
        }

        [UnityTest]
        public IEnumerator SteadyStateStep_WithCustomAbility_DoesNotAllocate()
        {
            var motor = CreateMotorOnFloor();
            var ability = new PassiveAbility();
            motor.AddAbility(ability);
            motor.Move(Vector2.up);
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);

            var beforeStepCount = ability.BeforeCount;
            var afterStepCount = ability.AfterCount;
            const int iterations = 2000;
            GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                motor.Step(0.02f);
            }

            var allocatedPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            Assert.That(ability.BeforeCount - beforeStepCount, Is.EqualTo(iterations));
            Assert.That(ability.AfterCount - afterStepCount, Is.EqualTo(iterations));
            Assert.That(allocatedPerStep, Is.LessThan(1.0), $"allocated per step: {allocatedPerStep:F4} bytes");
        }

        [UnityTest]
        public IEnumerator SteadyStateStep_WithContactSubscriber_DoesNotAllocate()
        {
            var motor = CreateMotorOnFloor();
            var contactCount = 0;
            Action<MotorContact> handler = _ => contactCount++;
            motor.ContactChanged += handler;
            motor.Move(Vector2.up);
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);

            const int iterations = 2000;
            GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                motor.Step(0.02f);
            }

            motor.ContactChanged -= handler;
            var allocatedPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            Assert.That(allocatedPerStep, Is.LessThan(1.0), $"allocated per step: {allocatedPerStep:F4} bytes");
        }
    }
}
