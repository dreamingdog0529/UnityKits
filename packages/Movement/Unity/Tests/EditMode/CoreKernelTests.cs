using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Movement.Tests
{
    public sealed class CoreKernelTests
    {
        [Test]
        public void MotorShapeMeta_CapsuleSphereBox_ComputesExpectedProperties()
        {
            var capsule = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f);
            Assert.That(capsule.Type, Is.EqualTo(MotorShapeType.Capsule));
            Assert.That(capsule.CanCrouch, Is.True);
            Assert.That(capsule.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(capsule.StandingFeetOffsetY, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(capsule.CrouchingFeetOffsetY, Is.EqualTo(0.625f).Within(1e-4f));

            var sphere = MotorShapeMeta.CreateSphere(0.5f);
            Assert.That(sphere.Type, Is.EqualTo(MotorShapeType.Sphere));
            Assert.That(sphere.CanCrouch, Is.False);
            Assert.That(sphere.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(sphere.StandingFeetOffsetY, Is.EqualTo(0.5f).Within(1e-4f));

            var box = MotorShapeMeta.CreateBox(new float3(0.8f, 1.8f, 1.0f), 1.1f, 0.01f);
            Assert.That(box.Type, Is.EqualTo(MotorShapeType.Box));
            Assert.That(box.CanCrouch, Is.True);
            Assert.That(box.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(box.BevelRadius, Is.EqualTo(0.01f).Within(1e-4f));
        }

        [Test]
        public void MotorSettingsBlob_CreateBlob_PreservesDefaults()
        {
            var data = MotorSettingsBlob.CreateDefault();
            using var blob = MotorSettingsBlob.CreateBlob(in data, Allocator.Temp);
            Assert.That(blob.IsCreated, Is.True);
            Assert.That(blob.Value.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(blob.Value.Step.MaxStepHeight, Is.EqualTo(0.45f).Within(1e-4f));
            Assert.That(blob.Value.SlopeLimitDegrees, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(blob.Value.SlopeLimitCos, Is.EqualTo(math.cos(math.radians(50f))).Within(1e-4f));
        }

        [Test]
        public void MotorSettingsBlob_Validate_RecomputesSlopeCosAndSanitizesInvalidValues()
        {
            var data = MotorSettingsBlob.CreateDefault();
            data.SlopeLimitDegrees = 30f;
            data.SlopeLimitCos = 0f;
            data.Radius = float.NaN;
            data.Height = 0.1f;
            data.Gravity = 9.81f;
            data.MaxFallSpeed = float.PositiveInfinity;
            data.Mass = -2f;
            data.Locomotion.MaxSpeed = float.NaN;
            data.Locomotion.AirControl = 2f;
            data.Jump.MaxJumps = -5;
            data.Jump.ReleaseVelocityScale = float.NegativeInfinity;
            data.Crouch.Height = 0.1f;
            data.Grounding.PerchOffset = 10f;
            data.Step.StepGroundingRadiusScale = 0f;

            using var blob = MotorSettingsBlob.CreateBlob(in data, Allocator.Temp);
            ref var v = ref blob.Value;

            Assert.That(v.SlopeLimitDegrees, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(v.SlopeLimitCos, Is.EqualTo(MotorMathBurst.SlopeLimitCos(30f)).Within(1e-5f));
            Assert.That(v.Radius, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(v.Height, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(v.Gravity, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(v.MaxFallSpeed, Is.EqualTo(40f).Within(1e-4f));
            Assert.That(v.Mass, Is.EqualTo(0.001f).Within(1e-6f));
            Assert.That(v.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(v.Locomotion.AirControl, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(v.Jump.MaxJumps, Is.EqualTo(0));
            Assert.That(v.Jump.ReleaseVelocityScale, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(v.Crouch.Height, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(v.Grounding.PerchOffset, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(v.Step.StepGroundingRadiusScale, Is.EqualTo(0.1f).Within(1e-4f));
        }

        [Test]
        public void MotorEntityFactory_UncreatedSettingsBlob_ThrowsArgumentException()
        {
            using var world = new World("MotorEntityFactoryValidationTest");
            var shape = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f);
            var uncreated = default(BlobAssetReference<MotorSettingsBlob>);

            Assert.Throws<ArgumentException>(() =>
                MotorEntityFactory.CreateCharacter(world.EntityManager, float3.zero, 0f, in shape, uncreated)
            );
            Assert.Throws<ArgumentException>(() =>
                MotorEntityFactory.CreateCrowdCharacter(world.EntityManager, float3.zero, 0f, in shape, uncreated)
            );
        }

        [Test]
        public void MotorColliderCache_HitClampAndClear_BehavesDeterministically()
        {
            MotorColliderCache.Clear();
            var world = new World("MotorColliderCacheDeterministicTest");
            try
            {
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(0));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(0));

                var filter = CollisionFilter.Default;
                var first = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0f,
                    filter
                );
                var hit = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0.25f,
                    filter
                );
                Assert.That(first.IsCreated, Is.True);
                Assert.That(hit, Is.EqualTo(first));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(1));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(1));

                // Clamped capsule inputs collapse to the same normalized cache key
                var clampedA = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Capsule,
                    float3.zero,
                    -5f,
                    -10f,
                    0f,
                    filter
                );
                var clampedB = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Capsule,
                    float3.zero,
                    0.005f,
                    0.01f,
                    0f,
                    filter
                );
                Assert.That(clampedA, Is.EqualTo(clampedB));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(2));

                // Clamped box bevel collapses to the same key
                var boxA = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Box,
                    new float3(0.5f, 0.5f, 0.5f),
                    0.5f,
                    1.0f,
                    10f,
                    filter
                );
                var boxB = MotorColliderCache.GetOrCreateCollider(
                    world,
                    MotorShapeType.Box,
                    new float3(0.5f, 0.5f, 0.5f),
                    0.5f,
                    1.0f,
                    0.25f,
                    filter
                );
                Assert.That(boxA, Is.EqualTo(boxB));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(3));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(3));

                Assert.Throws<InvalidOperationException>(() => MotorColliderCache.Clear());
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(3));

                world.Dispose();
                world = null;

                MotorColliderCache.Clear();
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(0));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(0));
            }
            finally
            {
                if (world != null && world.IsCreated)
                {
                    world.Dispose();
                }

                MotorColliderCache.Clear();
            }
        }

        [Test]
        public void MotorColliderCache_WorldValidation_RejectsNullAndDisposedWorld()
        {
            var shape = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f);
            var filter = CollisionFilter.Default;

            Assert.Throws<ArgumentNullException>(() => MotorColliderCache.GetOrCreateSet(null, in shape, filter));
            Assert.Throws<ArgumentNullException>(() =>
                MotorColliderCache.GetOrCreateCollider(
                    null,
                    MotorShapeType.Capsule,
                    shape.HalfExtents,
                    shape.Radius,
                    shape.StandingHeight,
                    0f,
                    filter
                )
            );

            var disposedWorld = new World("MotorColliderCacheDisposedWorldTest");
            disposedWorld.Dispose();

            Assert.Throws<ObjectDisposedException>(() =>
                MotorColliderCache.GetOrCreateSet(disposedWorld, in shape, filter)
            );
            Assert.Throws<ObjectDisposedException>(() =>
                MotorColliderCache.GetOrCreateCollider(
                    disposedWorld,
                    MotorShapeType.Capsule,
                    shape.HalfExtents,
                    shape.Radius,
                    shape.StandingHeight,
                    0f,
                    filter
                )
            );
        }

        [Test]
        public void MotorColliderCache_TwoWorlds_SharesBlobRejectsEarlyClearAndReclaimsAfterLastWorld()
        {
            MotorColliderCache.Clear();
            World worldA = null;
            World worldB = null;
            World worldC = null;
            try
            {
                worldA = new World("MotorColliderCacheWorldA");
                worldB = new World("MotorColliderCacheWorldB");
                var filter = CollisionFilter.Default;

                var sharedA = MotorColliderCache.GetOrCreateCollider(
                    worldA,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0f,
                    filter
                );
                var sharedB = MotorColliderCache.GetOrCreateCollider(
                    worldB,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0f,
                    filter
                );
                var uniqueB = MotorColliderCache.GetOrCreateCollider(
                    worldB,
                    MotorShapeType.Sphere,
                    new float3(0.5f),
                    0.5f,
                    1.0f,
                    0f,
                    filter
                );

                Assert.That(sharedA.IsCreated, Is.True);
                Assert.That(sharedB, Is.EqualTo(sharedA));
                Assert.That(uniqueB.IsCreated, Is.True);
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(2));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(3));

                // Early Clear rejects without partial disposal while both worlds are alive
                Assert.Throws<InvalidOperationException>(() => MotorColliderCache.Clear());
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(2));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(3));

                // Early shutdown hook reclaims nothing while both worlds are alive
                Assert.That(MotorColliderCache.ReclaimUnused(), Is.EqualTo(0));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(2));

                // Dispose worldB only: Clear still rejects without partial disposal
                worldB.Dispose();
                worldB = null;
                Assert.Throws<InvalidOperationException>(() => MotorColliderCache.Clear());
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(2));

                // Shutdown reclamation drops only worldB's unreferenced entry and preserves worldA's shared blob
                Assert.That(MotorColliderCache.ReclaimUnused(), Is.EqualTo(1));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(1));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(1));

                var stillSharedA = MotorColliderCache.GetOrCreateCollider(
                    worldA,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0f,
                    filter
                );
                Assert.That(stillSharedA, Is.EqualTo(sharedA));

                // Dispose the last borrowing world -> Clear reclaims all entries cleanly
                worldA.Dispose();
                worldA = null;
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(0));
                MotorColliderCache.Clear();
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(0));
                MotorColliderCache.Clear();
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(0));

                // Re-entry after full reclamation leaves zero residuals after disposal
                worldC = new World("MotorColliderCacheWorldC");
                var reentry = MotorColliderCache.GetOrCreateCollider(
                    worldC,
                    MotorShapeType.Capsule,
                    new float3(0.5f, 1.0f, 0.5f),
                    0.5f,
                    2.0f,
                    0f,
                    filter
                );
                Assert.That(reentry.IsCreated, Is.True);
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(1));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(1));

                worldC.Dispose();
                worldC = null;
                Assert.That(MotorColliderCache.ReclaimUnused(), Is.EqualTo(1));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(0));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(0));
            }
            finally
            {
                if (worldA != null && worldA.IsCreated)
                {
                    worldA.Dispose();
                }

                if (worldB != null && worldB.IsCreated)
                {
                    worldB.Dispose();
                }

                if (worldC != null && worldC.IsCreated)
                {
                    worldC.Dispose();
                }

                MotorColliderCache.Clear();
            }
        }

        [Test]
        public void MotorMathBurst_BoundaryGuards_ReturnSafeValues()
        {
            var current = new float3(2f, 0f, -1f);
            var desired = new float3(5f, 0f, 0f);
            MotorMathBurst.StepPlanarVelocity(in current, in desired, 20f, 8f, 0f, out var zeroDt);
            Assert.That(zeroDt, Is.EqualTo(current));

            MotorMathBurst.StepPlanarVelocity(in current, in desired, 20f, 8f, -0.02f, out var negDt);
            Assert.That(negDt, Is.EqualTo(current));

            MotorMathBurst.StepPlanarVelocity(in current, in desired, 20f, 8f, float.NaN, out var nanDt);
            Assert.That(nanDt, Is.EqualTo(current));

            var nanCurrent = new float3(float.NaN, 0f, 0f);
            MotorMathBurst.StepPlanarVelocity(in nanCurrent, in desired, 20f, 8f, 0.02f, out var nanCurResult);
            Assert.That(nanCurResult, Is.EqualTo(float3.zero));

            var pos = new float3(1f, 0f, 0f);
            var origin = float3.zero;
            MotorMathBurst.ExplosionDeltaVelocity(in pos, in origin, 10f, 5f, 0f, out var zeroMassExp);
            Assert.That(zeroMassExp, Is.EqualTo(float3.zero));

            MotorMathBurst.ExplosionDeltaVelocity(in pos, in origin, 10f, 5f, -1f, out var negMassExp);
            Assert.That(negMassExp, Is.EqualTo(float3.zero));

            MotorMathBurst.ExplosionDeltaVelocity(in pos, in origin, 10f, float.NaN, 1f, out var nanRadiusExp);
            Assert.That(nanRadiusExp, Is.EqualTo(float3.zero));

            MotorMathBurst.ExplosionDeltaVelocity(
                in pos,
                in origin,
                10f,
                float.PositiveInfinity,
                1f,
                out var infRadiusExp
            );
            Assert.That(infRadiusExp, Is.EqualTo(float3.zero));

            var pusherVel = new float3(4f, 0f, 0f);
            MotorMathBurst.DeltaVelocityForPush(in pusherVel, 0f, 0f, out var zeroTotalPush);
            Assert.That(zeroTotalPush, Is.EqualTo(float3.zero));

            MotorMathBurst.DeltaVelocityForPush(in pusherVel, -1f, 0.5f, out var negTotalPush);
            Assert.That(negTotalPush, Is.EqualTo(float3.zero));

            var charPos = new float3(1f, 0f, 0f);
            var prevPos = float3.zero;
            var curPos = new float3(2f, 0f, 0f);
            var prevRot = quaternion.identity;
            var curRot = quaternion.RotateY(math.radians(90f));
            MotorMathBurst.ComputePlatformCarry(
                in charPos,
                in prevPos,
                in prevRot,
                in curPos,
                in curRot,
                0.02f,
                followMovement: false,
                followRotation: true,
                out var carriedPos,
                out var yawDelta,
                out var pointVel
            );
            Assert.That(carriedPos, Is.EqualTo(charPos));
            Assert.That(pointVel, Is.EqualTo(float3.zero));
            Assert.That(yawDelta, Is.EqualTo(90f).Within(1e-3f));
        }

        [Test]
        public void SlopeLimitOverrideData_FromDegrees_FallsBackOnNonFiniteAndClamps()
        {
            var nanData = SlopeLimitOverrideData.FromDegrees(float.NaN);
            Assert.That(nanData.SlopeLimitDegrees, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(nanData.SlopeLimitCos, Is.EqualTo(MotorMathBurst.SlopeLimitCos(50f)).Within(1e-5f));

            var infData = SlopeLimitOverrideData.FromDegrees(float.PositiveInfinity);
            Assert.That(infData.SlopeLimitDegrees, Is.EqualTo(50f).Within(1e-4f));

            var lowData = SlopeLimitOverrideData.FromDegrees(-15f);
            Assert.That(lowData.SlopeLimitDegrees, Is.EqualTo(0f).Within(1e-4f));

            var highData = SlopeLimitOverrideData.FromDegrees(120f);
            Assert.That(highData.SlopeLimitDegrees, Is.EqualTo(90f).Within(1e-4f));
        }

        [Test]
        public void MotorJumpState_MultiJumpAndBuffer_BehavesDeterministically()
        {
            var settings = MotorSettingsBlob.CreateDefault().Jump;
            settings.BufferTime = 0.15f;
            var jump = default(MotorJumpState);
            jump.Reset(settings.MaxJumps);
            jump.OnGroundedChanged(true, in settings);
            Assert.That(jump.Remaining, Is.EqualTo(2));

            Assert.That(jump.PressJump(in settings), Is.True);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out var impulse), Is.True);
            Assert.That(impulse, Is.EqualTo(settings.Impulse).Within(1e-4f));
            Assert.That(jump.Remaining, Is.EqualTo(1));

            jump.OnGroundedChanged(false, in settings);
            Assert.That(jump.PressJump(in settings), Is.True);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out _), Is.True);
            Assert.That(jump.Remaining, Is.EqualTo(0));

            // Buffered jump while airborne triggers upon landing
            Assert.That(jump.PressJump(in settings), Is.False);
            jump.TickAfterStep(0.05f, false, in settings);
            jump.OnGroundedChanged(true, in settings);
            jump.TickAfterStep(0.02f, true, in settings);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out var bufferedImpulse), Is.True);
            Assert.That(bufferedImpulse, Is.EqualTo(settings.Impulse).Within(1e-4f));
        }

        [Test]
        public void MotorColliderCache_BlobOwnershipBalance_ProtectsWarmHitAndReclaimsAfterWorldDisposeAndRejectsDuringShutdown()
        {
            MotorColliderCache.ReclaimUnused();
            var baselineCached = MotorColliderCache.CachedCount;
            var baselineLeases = MotorColliderCache.ActiveLeaseCount;

            var worldA = new World("MotorColliderCacheBalanceWorldA");
            var worldB = new World("MotorColliderCacheBalanceWorldB");
            try
            {
                var shape = MotorShapeMeta.CreateCapsule(0.41f, 1.87f, 1.13f);
                var setA = MotorColliderCache.GetOrCreateSet(worldA, in shape, CollisionFilter.Default);
                Assert.That(setA.StandingCollider.IsCreated, Is.True);
                Assert.That(setA.CrouchingCollider.IsCreated, Is.True);
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(baselineCached + 2));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(baselineLeases + 2));

                // Warm cache hit from a second World must share the blobs without increasing CachedCount.
                var setB = MotorColliderCache.GetOrCreateSet(worldB, in shape, CollisionFilter.Default);
                Assert.That(setB.StandingCollider == setA.StandingCollider, Is.True);
                Assert.That(setB.CrouchingCollider == setA.CrouchingCollider, Is.True);
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(baselineCached + 2));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(baselineLeases + 4));

                Assert.Throws<InvalidOperationException>(() => MotorColliderCache.Clear());

                // A shutting-down World must reject new borrows while keeping warm-hit blobs alive for live borrowers.
                MotorColliderCache.NotifyWorldShuttingDown(worldA);
                Assert.That(MotorColliderCache.IsWorldShuttingDown(worldA), Is.True);
                Assert.Throws<ObjectDisposedException>(() =>
                    MotorColliderCache.GetOrCreateSet(worldA, in shape, CollisionFilter.Default)
                );
                Assert.That(setB.StandingCollider.IsCreated, Is.True);
                Assert.That(setB.CrouchingCollider.IsCreated, Is.True);

                worldA.Dispose();
                worldA = null;
                MotorColliderCache.ReclaimUnused();

                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(baselineCached + 2));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(baselineLeases + 2));
                Assert.That(setB.StandingCollider.IsCreated, Is.True);
                Assert.That(setB.CrouchingCollider.IsCreated, Is.True);

                worldB.Dispose();
                worldB = null;
                var reclaimed = MotorColliderCache.ReclaimUnused();

                Assert.That(reclaimed, Is.GreaterThanOrEqualTo(2));
                Assert.That(MotorColliderCache.CachedCount, Is.EqualTo(baselineCached));
                Assert.That(MotorColliderCache.ActiveLeaseCount, Is.EqualTo(baselineLeases));
            }
            finally
            {
                if (worldA != null && worldA.IsCreated)
                {
                    worldA.Dispose();
                }

                if (worldB != null && worldB.IsCreated)
                {
                    worldB.Dispose();
                }

                MotorColliderCache.ReclaimUnused();
            }
        }
    }
}
