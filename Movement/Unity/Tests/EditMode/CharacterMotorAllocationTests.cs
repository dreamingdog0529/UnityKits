using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorAllocationTests
    {
        private sealed class FlatFloorSurface : IMovementSurface
        {
            public GameObject GameObject => null;
            public CharacterMotor Motor => null;
            public float? SlopeLimitOverrideDegrees => null;

            public bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation)
            {
                position = default;
                rotation = Quaternion.identity;
                return false;
            }

            public bool HasDynamicBody => false;
            public float BodyMass => 0f;

            public Vector3 GetPointVelocity(Vector3 worldPoint) => Vector3.zero;

            public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint) { }

            public void ApplyForce(Vector3 force) { }
        }

        private sealed class ZeroAllocFloorBackend : IMovementBackend
        {
            private readonly FlatFloorSurface _surface = new FlatFloorSurface();

            public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
            {
                if (hits.Length > 0 && direction.y < 0f)
                {
                    hits[0] = new MovementHit(new Vector3(center.x, 0f, center.z), Vector3.up, 0.05f, _surface);
                    return 1;
                }

                return 0;
            }

            public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces) => 0;

            public void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height) { }

            public void SyncPose(Vector3 position, Quaternion rotation, float height) { }

            public void DetachPresence() { }

            public void Dispose() { }
        }

        private sealed class PassiveAbility : MovementAbility
        {
            public int BeforeCount;
            public int AfterCount;

            public override void OnBeforeStep(in AbilityContext context) => BeforeCount++;

            public override void OnAfterStep(in AbilityContext context) => AfterCount++;
        }

        [Test]
        public void SteadyStateStep_WithoutAbilities_DoesNotAllocate()
        {
            var obj = new GameObject("AllocTestMotor");
            try
            {
                obj.transform.position = new Vector3(0f, 1f, 0f);
                obj.SetActive(false);
                var motor = obj.AddComponent<CharacterMotor>();
                motor.SetBackend(new ZeroAllocFloorBackend());
                obj.SetActive(true);

                motor.Move(Vector2.up);
                for (var i = 0; i < 20; i++)
                {
                    motor.Step(0.02f);
                }

                const int iterations = 10000;
                GC.Collect();
                var beforeBytes = Profiler.GetMonoUsedSizeLong();
                for (var i = 0; i < iterations; i++)
                {
                    motor.Step(0.02f);
                }

                var allocatedPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
                Assert.That(allocatedPerStep, Is.LessThan(1.0), $"allocated per step: {allocatedPerStep:F4} bytes");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        [Test]
        public void SteadyStateStep_WithCustomAbility_DoesNotAllocate()
        {
            var obj = new GameObject("AllocTestMotorWithAbility");
            try
            {
                obj.transform.position = new Vector3(0f, 1f, 0f);
                obj.SetActive(false);
                var motor = obj.AddComponent<CharacterMotor>();
                motor.SetBackend(new ZeroAllocFloorBackend());
                var ability = new PassiveAbility();
                motor.AddAbility(ability);
                obj.SetActive(true);

                motor.Move(Vector2.up);
                for (var i = 0; i < 20; i++)
                {
                    motor.Step(0.02f);
                }

                const int iterations = 10000;
                GC.Collect();
                var beforeBytes = Profiler.GetMonoUsedSizeLong();
                for (var i = 0; i < iterations; i++)
                {
                    motor.Step(0.02f);
                }

                var allocatedPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
                Assert.That(ability.BeforeCount, Is.EqualTo(iterations + 20));
                Assert.That(ability.AfterCount, Is.EqualTo(iterations + 20));
                Assert.That(allocatedPerStep, Is.LessThan(1.0), $"allocated per step: {allocatedPerStep:F4} bytes");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
