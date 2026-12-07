using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.CharacterController;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine.Profiling;

namespace UnityKits.Movement.Core.Tests
{
    public sealed class CoreMotorPlayModeTests
    {
        private const float FixedDt = 0.02f;
        private const float StartRunwayLength = 3f;
        private const float MotorStartX = -1.5f;
        private const float GoalMargin = 0.5f;
        private const float CourseWidth = 6f;
        private const float BaseY = -4f;
        private const float MinSlabThickness = 1f;
        private const float StallThreshold = 0.30f;
        private const float MinForwardAdvance = 0.01f;
        private const float SpeedParityToleranceRatio = 0.05f;

        private World _world;
        private readonly List<BlobAssetReference<Collider>> _ownedColliders = new List<BlobAssetReference<Collider>>();
        private BlobAssetReference<MotorSettingsBlob> _defaultSettingsBlob;
        private float _cursorX;
        private float _currentY;
        private double _elapsedTime;

        [SetUp]
        public void SetUp()
        {
            _world = new World("MovementCoreTestWorld");
            _world.GetOrCreateSystem<BuildPhysicsWorld>();
            _world.GetOrCreateSystem<StoreKinematicCharacterBodyPropertiesSystem>();
            _world.GetOrCreateSystem<MovementPrepareAndCrouchSystem>();
            _world.GetOrCreateSystem<MovementCharacterPhysicsUpdateSystem>();
            _world.GetOrCreateSystem<KinematicCharacterDeferredImpulsesSystem>();
            _world.GetOrCreateSystem<TrackedTransformFixedSimulationSystem>();
            _world.EntityManager.CreateSingleton(PhysicsStep.Default);

            var defaults = MotorSettingsBlob.CreateDefault();
            defaults.CollisionLayers = ~0u;
            _defaultSettingsBlob = MotorSettingsBlob.CreateBlob(in defaults, Allocator.Persistent);
            _elapsedTime = 0d;
            _cursorX = -StartRunwayLength;
            _currentY = 0f;
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
            _world = null;
            if (_defaultSettingsBlob.IsCreated)
            {
                _defaultSettingsBlob.Dispose();
            }

            for (var i = 0; i < _ownedColliders.Count; i++)
            {
                if (_ownedColliders[i].IsCreated)
                {
                    _ownedColliders[i].Dispose();
                }
            }

            _ownedColliders.Clear();
        }

        private Entity CreateStaticBox(float3 center, float3 size, quaternion? rotation = null)
        {
            var blob = BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = size,
                    BevelRadius = 0f,
                }
            );
            _ownedColliders.Add(blob);

            var em = _world.EntityManager;
            var entity = em.CreateEntity();
            var rot = rotation ?? quaternion.identity;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(center, rot));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.TRS(center, rot, new float3(1f)) });
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            return entity;
        }

        private void CreateSlab(float startX, float endX, float topY)
        {
            var length = endX - startX;
            var bottomY = math.min(BaseY, topY - MinSlabThickness);
            var height = topY - bottomY;
            CreateStaticBox(
                new float3((startX + endX) * 0.5f, bottomY + height * 0.5f, 0f),
                new float3(length, height, CourseWidth)
            );
        }

        private void BeginCourse()
        {
            _cursorX = -StartRunwayLength;
            _currentY = 0f;
            AddFlat(StartRunwayLength);
        }

        private void AddFlat(float length)
        {
            CreateSlab(_cursorX, _cursorX + length, _currentY);
            _cursorX += length;
        }

        private void AddSingleStepUp(float height, float runBefore, float landingLength)
        {
            if (runBefore > 0f)
            {
                CreateSlab(_cursorX, _cursorX + runBefore, _currentY);
                _cursorX += runBefore;
            }

            _currentY += height;
            CreateSlab(_cursorX, _cursorX + landingLength, _currentY);
            _cursorX += landingLength;
        }

        private void AddSingleStepDown(float height, float runBefore, float landingLength)
        {
            if (runBefore > 0f)
            {
                CreateSlab(_cursorX, _cursorX + runBefore, _currentY);
                _cursorX += runBefore;
            }

            _currentY -= height;
            CreateSlab(_cursorX, _cursorX + landingLength, _currentY);
            _cursorX += landingLength;
        }

        private void AddStaircaseUp(int count, float riser, float tread, float landingLength)
        {
            for (var i = 0; i < count; i++)
            {
                _currentY += riser;
                CreateSlab(_cursorX, _cursorX + tread, _currentY);
                _cursorX += tread;
            }

            if (landingLength > 0f)
            {
                CreateSlab(_cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }
        }

        private void AddStaircaseDown(int count, float riser, float tread, float landingLength)
        {
            for (var i = 0; i < count; i++)
            {
                _currentY -= riser;
                CreateSlab(_cursorX, _cursorX + tread, _currentY);
                _cursorX += tread;
            }

            if (landingLength > 0f)
            {
                CreateSlab(_cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }
        }

        private void AddGrooveSequence(
            int count,
            float grooveWidth,
            float grooveDepth,
            float ridgeWidth,
            float landingLength
        )
        {
            for (var i = 0; i < count; i++)
            {
                CreateSlab(_cursorX, _cursorX + grooveWidth, _currentY - grooveDepth);
                _cursorX += grooveWidth;

                var isLast = i == count - 1;
                var nextWidth = isLast ? math.max(ridgeWidth, landingLength) : ridgeWidth;
                CreateSlab(_cursorX, _cursorX + nextWidth, _currentY);
                _cursorX += nextWidth;
            }
        }

        private void AddConsecutiveSteps(
            int count,
            float stepHeight,
            float barLength,
            float gapLength,
            float landingLength
        )
        {
            for (var i = 0; i < count; i++)
            {
                CreateSlab(_cursorX, _cursorX + barLength, _currentY + stepHeight);
                _cursorX += barLength;

                var isLast = i == count - 1;
                var nextGap = isLast ? math.max(gapLength, landingLength) : gapLength;
                CreateSlab(_cursorX, _cursorX + nextGap, _currentY);
                _cursorX += nextGap;
            }
        }

        private void AddLowUnevenRoad(float[] heightOffsets, float tileLength, float landingLength)
        {
            for (var i = 0; i < heightOffsets.Length; i++)
            {
                CreateSlab(_cursorX, _cursorX + tileLength, _currentY + heightOffsets[i]);
                _cursorX += tileLength;
            }

            if (landingLength > 0f)
            {
                CreateSlab(_cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }
        }

        private static MotorShapeMeta CreateShape(MotorShapeType type)
        {
            return type switch
            {
                MotorShapeType.Sphere => MotorShapeMeta.CreateSphere(0.5f),
                MotorShapeType.Box => MotorShapeMeta.CreateBox(new float3(1.0f, 2.0f, 1.0f), 1.25f, 0.01f),
                _ => MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f),
            };
        }

        private void StepOnce()
        {
            _elapsedTime += FixedDt;
            _world.SetTime(new TimeData(_elapsedTime, FixedDt));
            _world.GetExistingSystem<TrackedTransformFixedSimulationSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<BuildPhysicsWorld>().Update(_world.Unmanaged);
            _world.GetExistingSystem<StoreKinematicCharacterBodyPropertiesSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<MovementPrepareAndCrouchSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<MovementCharacterPhysicsUpdateSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<KinematicCharacterDeferredImpulsesSystem>().Update(_world.Unmanaged);
            _world.EntityManager.CompleteAllTrackedJobs();
        }

        private (
            bool reached,
            bool snagged,
            bool fellOut,
            float elapsed,
            float maxX,
            float maxStall,
            float3 finalPos
        ) RunCourse(MotorShapeType shapeType, float goalX)
        {
            var shape = CreateShape(shapeType);
            var startY = shape.StandingFeetOffsetY + 0.05f;
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(MotorStartX, startY, 0f),
                90f,
                in shape,
                _defaultSettingsBlob,
                simulateDynamicBody: false
            );
            var em = _world.EntityManager;

            for (var i = 0; i < 10; i++)
            {
                StepOnce();
            }

            Assert.That(
                em.GetComponentData<KinematicCharacterBody>(entity).IsGrounded,
                Is.True,
                $"[{shapeType}] Failed to ground before start."
            );

            em.SetComponentData(entity, new MotorInput { DesiredDirection = new float3(1f, 0f, 0f) });

            var startX = em.GetComponentData<LocalTransform>(entity).Position.x;
            var maxForwardX = startX;
            var elapsed = 0f;
            var stalled = 0f;
            var maxStall = 0f;
            var timeout = (goalX - startX) / 1.5f + 5f;
            var reached = false;
            var snagged = false;
            var fellOut = false;

            while (elapsed < timeout)
            {
                StepOnce();
                elapsed += FixedDt;
                var pos = em.GetComponentData<LocalTransform>(entity).Position;
                if (pos.y < -10f)
                {
                    fellOut = true;
                    break;
                }

                if (pos.x >= goalX)
                {
                    reached = true;
                    maxForwardX = math.max(maxForwardX, pos.x);
                    break;
                }

                if (pos.x >= maxForwardX + MinForwardAdvance)
                {
                    maxForwardX = pos.x;
                    stalled = 0f;
                }
                else
                {
                    stalled += FixedDt;
                    if (stalled > maxStall)
                    {
                        maxStall = stalled;
                    }

                    if (stalled >= StallThreshold)
                    {
                        snagged = true;
                        break;
                    }
                }
            }

            var finalPos = em.GetComponentData<LocalTransform>(entity).Position;
            return (reached, snagged, fellOut, elapsed, maxForwardX, maxStall, finalPos);
        }

        [Test]
        [TestCase(MotorShapeType.Capsule)]
        [TestCase(MotorShapeType.Sphere)]
        [TestCase(MotorShapeType.Box)]
        public void StepCourse_MicroSteps_WalksThroughWithoutSnag(MotorShapeType shape)
        {
            BeginCourse();
            AddSingleStepUp(0.02f, 1.5f, 1.5f);
            AddSingleStepUp(0.03f, 1.0f, 1.5f);
            AddSingleStepUp(0.05f, 1.0f, 1.5f);
            AddSingleStepUp(0.08f, 1.0f, 1.5f);
            AddSingleStepUp(0.12f, 1.0f, 1.5f);
            AddSingleStepUp(0.15f, 1.0f, 2.0f);

            var goalX = _cursorX - GoalMargin;
            var r = RunCourse(shape, goalX);
            TestContext.Out.WriteLine(
                $"[Core MicroSteps {shape}] elapsed={r.elapsed:F2}s, maxStall={r.maxStall:F2}s, pos={r.finalPos}"
            );
            Assert.That(r.snagged, Is.False);
            Assert.That(r.fellOut, Is.False);
            Assert.That(r.reached, Is.True);
        }

        [Test]
        [TestCase(MotorShapeType.Capsule)]
        [TestCase(MotorShapeType.Sphere)]
        [TestCase(MotorShapeType.Box)]
        public void StepCourse_MediumAndHighSteps_WalksThroughWithoutSnag(MotorShapeType shape)
        {
            BeginCourse();
            AddSingleStepUp(0.20f, 1.5f, 1.5f);
            AddSingleStepUp(0.25f, 1.0f, 1.5f);
            AddSingleStepUp(0.30f, 1.0f, 1.5f);
            AddSingleStepUp(0.35f, 1.0f, 1.5f);
            AddSingleStepUp(0.40f, 1.0f, 1.5f);
            AddSingleStepUp(0.44f, 1.0f, 2.0f);

            var goalX = _cursorX - GoalMargin;
            var r = RunCourse(shape, goalX);
            TestContext.Out.WriteLine(
                $"[Core MediumHighSteps {shape}] elapsed={r.elapsed:F2}s, maxStall={r.maxStall:F2}s, pos={r.finalPos}"
            );
            Assert.That(r.snagged, Is.False);
            Assert.That(r.fellOut, Is.False);
            Assert.That(r.reached, Is.True);
        }

        [Test]
        [TestCase(MotorShapeType.Capsule)]
        [TestCase(MotorShapeType.Sphere)]
        [TestCase(MotorShapeType.Box)]
        public void StepCourse_UltraNarrowTread_WalksThroughWithoutSnag(MotorShapeType shape)
        {
            BeginCourse();
            AddStaircaseUp(6, 0.25f, 0.10f, 2.0f);
            AddStaircaseDown(6, 0.25f, 0.10f, 2.0f);

            var goalX = _cursorX - GoalMargin;
            var r = RunCourse(shape, goalX);
            TestContext.Out.WriteLine(
                $"[Core UltraNarrowTread {shape}] elapsed={r.elapsed:F2}s, maxStall={r.maxStall:F2}s, pos={r.finalPos}"
            );
            Assert.That(r.snagged, Is.False);
            Assert.That(r.fellOut, Is.False);
            Assert.That(r.reached, Is.True);
        }

        [Test]
        [TestCase(MotorShapeType.Capsule)]
        [TestCase(MotorShapeType.Sphere)]
        [TestCase(MotorShapeType.Box)]
        public void StepCourse_FullAllTerrainCategories_WalksThroughWithoutSnag(MotorShapeType shape)
        {
            BeginCourse();
            AddSingleStepUp(0.15f, 1.0f, 1.5f);
            AddSingleStepUp(0.35f, 1.0f, 1.5f);
            AddStaircaseUp(5, 0.20f, 0.35f, 1.5f);
            AddStaircaseDown(5, 0.20f, 0.35f, 1.5f);
            AddGrooveSequence(3, 0.50f, 0.25f, 0.60f, 1.5f);
            AddConsecutiveSteps(3, 0.25f, 0.40f, 0.60f, 1.5f);
            AddLowUnevenRoad(new[] { 0.03f, 0.08f, 0.02f, 0.10f, 0.05f, 0.12f, 0.04f, 0.09f }, 0.30f, 2.0f);

            var goalX = _cursorX - GoalMargin;
            var r = RunCourse(shape, goalX);
            TestContext.Out.WriteLine(
                $"[Core FullCourse {shape}] elapsed={r.elapsed:F2}s, maxStall={r.maxStall:F2}s, pos={r.finalPos}"
            );
            Assert.That(r.snagged, Is.False);
            Assert.That(r.fellOut, Is.False);
            Assert.That(r.reached, Is.True);
        }

        [Test]
        [TestCase(MotorShapeType.Capsule)]
        [TestCase(MotorShapeType.Sphere)]
        [TestCase(MotorShapeType.Box)]
        public void StepCourse_SpeedParity_MaintainsFlatGroundHorizontalSpeed(MotorShapeType shape)
        {
            BeginCourse();
            AddFlat(13.5f);
            var flatGoalX = _cursorX - GoalMargin;
            var flat = RunCourse(shape, flatGoalX);
            Assert.That(flat.reached, Is.True);

            TearDown();
            SetUp();

            BeginCourse();
            AddSingleStepUp(0.25f, 1.0f, 1.5f);
            AddStaircaseUp(5, 0.20f, 0.35f, 1.5f);
            AddStaircaseDown(5, 0.20f, 0.35f, 1.5f);
            AddSingleStepDown(0.25f, 1.0f, 1.5f);
            AddFlat(2.0f);
            var stepGoalX = _cursorX - GoalMargin;
            var step = RunCourse(shape, stepGoalX);

            var distance = flatGoalX - MotorStartX;
            var flatSpeed = distance / flat.elapsed;
            var stepSpeed = distance / step.elapsed;
            var diffPct = math.abs(stepSpeed - flatSpeed) / flatSpeed * 100f;
            TestContext.Out.WriteLine(
                $"[Core SpeedParity {shape}] flat={flat.elapsed:F2}s ({flatSpeed:F3}m/s), steps={step.elapsed:F2}s ({stepSpeed:F3}m/s), diff={diffPct:F2}%"
            );

            Assert.That(step.snagged, Is.False);
            Assert.That(step.reached, Is.True);
            Assert.That(stepSpeed, Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio));
        }

        [Test]
        public void CoreMotor_MultiJumpAndLandingEvent_FiresAsExpected()
        {
            CreateStaticBox(new float3(0f, -0.5f, 0f), new float3(50f, 1f, 50f));
            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(0f, 1.05f, 0f),
                0f,
                in shape,
                _defaultSettingsBlob
            );
            var em = _world.EntityManager;

            for (var i = 0; i < 10; i++)
            {
                StepOnce();
            }

            Assert.That(em.GetComponentData<KinematicCharacterBody>(entity).IsGrounded, Is.True);
            Assert.That(em.GetComponentData<MotorJumpState>(entity).Remaining, Is.EqualTo(2));

            // Jump 1
            em.SetComponentData(entity, new MotorInput { Flags = MotorInput.FlagJumpPressed });
            StepOnce();
            Assert.That(em.GetComponentData<MotorJumpState>(entity).Remaining, Is.EqualTo(1));
            Assert.That(em.GetComponentData<KinematicCharacterBody>(entity).IsGrounded, Is.False);

            // Air jump 2
            for (var i = 0; i < 5; i++)
            {
                StepOnce();
            }

            em.SetComponentData(entity, new MotorInput { Flags = MotorInput.FlagJumpPressed });
            StepOnce();
            Assert.That(em.GetComponentData<MotorJumpState>(entity).Remaining, Is.EqualTo(0));

            // Clear event flags and wait to land
            em.SetComponentData(entity, new MotorEventFlags());
            em.SetComponentEnabled<MotorEventFlags>(entity, false);

            var landed = false;
            var impactSpeed = 0f;
            for (var i = 0; i < 150; i++)
            {
                StepOnce();
                if (em.IsComponentEnabled<MotorEventFlags>(entity))
                {
                    var evt = em.GetComponentData<MotorEventFlags>(entity);
                    if ((evt.ChangedMask & MotorEventFlags.MaskLanded) != 0)
                    {
                        landed = true;
                        impactSpeed = evt.LandingImpactSpeed;
                        break;
                    }
                }
            }

            Assert.That(landed, Is.True, "Expected Landed event flag to be set upon landing.");
            Assert.That(impactSpeed, Is.GreaterThan(1f));
            Assert.That(em.GetComponentData<MotorJumpState>(entity).Remaining, Is.EqualTo(2));
        }

        [Test]
        public void CoreMotor_CrouchAndOverheadObstruction_SwapsSharedColliderBlob()
        {
            CreateStaticBox(new float3(0f, -0.5f, 0f), new float3(50f, 1f, 50f));
            // Ceiling at y = 1.6m (blocks standing height 2.0m, allows crouch height 1.25m)
            CreateStaticBox(new float3(0f, 2.1f, 0f), new float3(4f, 1f, 4f));

            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(5f, 1.05f, 0f),
                0f,
                in shape,
                _defaultSettingsBlob
            );
            var em = _world.EntityManager;
            var colliderSet = em.GetComponentData<MotorColliderSet>(entity);

            for (var i = 0; i < 10; i++)
            {
                StepOnce();
            }

            // Crouch in open area
            em.SetComponentData(entity, new MotorCrouchState { Desired = 1 });
            StepOnce();
            Assert.That(em.GetComponentData<MotorGameplayState>(entity).IsCrouching, Is.True);
            Assert.That(em.GetComponentData<PhysicsCollider>(entity).Value, Is.EqualTo(colliderSet.CrouchingCollider));

            // Move under ceiling via teleport
            em.SetComponentData(
                entity,
                new MotorPendingMotion
                {
                    QueuedPosition = new float3(0f, 0.7f, 0f),
                    Flags = MotorPendingMotion.FlagHasPosition,
                }
            );
            em.SetComponentEnabled<MotorPendingMotion>(entity, true);
            StepOnce();

            // Attempt to stand up under ceiling -> must remain crouched
            var crouchComp = em.GetComponentData<MotorCrouchState>(entity);
            crouchComp.Desired = 0;
            em.SetComponentData(entity, crouchComp);
            for (var i = 0; i < 5; i++)
            {
                StepOnce();
            }

            Assert.That(
                em.GetComponentData<MotorGameplayState>(entity).IsCrouching,
                Is.True,
                "Should remain crouched under low ceiling."
            );

            // Move back to open area -> stands up cleanly
            em.SetComponentData(
                entity,
                new MotorPendingMotion
                {
                    QueuedPosition = new float3(5f, 0.7f, 0f),
                    Flags = MotorPendingMotion.FlagHasPosition,
                }
            );
            em.SetComponentEnabled<MotorPendingMotion>(entity, true);
            StepOnce();
            StepOnce();
            Assert.That(em.GetComponentData<MotorGameplayState>(entity).IsCrouching, Is.False);
            Assert.That(em.GetComponentData<PhysicsCollider>(entity).Value, Is.EqualTo(colliderSet.StandingCollider));
        }

        [Test]
        public void CoreMotor_IgnoreEntity_PassesThroughIgnoredWall()
        {
            CreateStaticBox(new float3(0f, -0.5f, 0f), new float3(50f, 1f, 50f));
            var wall = CreateStaticBox(new float3(2f, 1f, 0f), new float3(0.5f, 2f, 6f));

            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(0f, 1.05f, 0f),
                90f,
                in shape,
                _defaultSettingsBlob
            );
            var em = _world.EntityManager;
            em.GetBuffer<MotorIgnoredEntity>(entity).Add(new MotorIgnoredEntity { Target = wall });
            em.SetComponentData(entity, new MotorInput { DesiredDirection = new float3(1f, 0f, 0f) });

            for (var i = 0; i < 60; i++)
            {
                StepOnce();
            }

            Assert.That(em.GetComponentData<LocalTransform>(entity).Position.x, Is.GreaterThan(3.5f));
        }

        [Test]
        public void CoreMotor_SlopeLimitOverride_RespectsSurfaceOverride()
        {
            // 60-degree ramp (exceeds default 50-degree limit)
            var rampRot = quaternion.RotateZ(math.radians(60f));
            var ramp = CreateStaticBox(new float3(0f, 0f, 0f), new float3(10f, 0.5f, 10f), rampRot);
            _world.EntityManager.AddComponentData(ramp, SlopeLimitOverrideData.FromDegrees(70f));

            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(0f, 1.5f, 0f),
                0f,
                in shape,
                _defaultSettingsBlob
            );
            var em = _world.EntityManager;

            for (var i = 0; i < 20; i++)
            {
                StepOnce();
            }

            Assert.That(
                em.GetComponentData<KinematicCharacterBody>(entity).IsGrounded,
                Is.True,
                "Expected character to ground on 60deg ramp when SlopeLimitOverrideData is 70deg."
            );
        }

        [Test]
        public void CoreMotor_MovingPlatform_CarriesCharacter()
        {
            var platform = CreateStaticBox(new float3(0f, -0.5f, 0f), new float3(6f, 1f, 6f));
            var em = _world.EntityManager;
            em.AddComponentData(platform, new PhysicsVelocity { Linear = new float3(2f, 0f, 0f) });
            em.AddComponentData(platform, PhysicsMass.CreateKinematic(MassProperties.UnitSphere));
            em.AddComponentData(
                platform,
                new TrackedTransform
                {
                    CurrentFixedRateTransform = RigidTransform.identity,
                    PreviousFixedRateTransform = RigidTransform.identity,
                }
            );

            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                em,
                new float3(0f, 1.05f, 0f),
                0f,
                in shape,
                _defaultSettingsBlob
            );

            for (var i = 0; i < 10; i++)
            {
                StepOnce();
            }

            Assert.That(em.GetComponentData<KinematicCharacterBody>(entity).IsGrounded, Is.True);
            var startX = em.GetComponentData<LocalTransform>(entity).Position.x;

            // Move platform manually along +X each step
            for (var i = 0; i < 25; i++)
            {
                var pTransform = em.GetComponentData<LocalTransform>(platform);
                pTransform.Position.x += 2f * FixedDt;
                em.SetComponentData(platform, pTransform);
                em.SetComponentData(platform, new LocalToWorld { Value = float4x4.Translate(pTransform.Position) });
                StepOnce();
            }

            var endX = em.GetComponentData<LocalTransform>(entity).Position.x;
            Assert.That(
                endX - startX,
                Is.GreaterThan(0.8f),
                $"Character should be carried by moving platform (moved {endX - startX:F3}m)."
            );
        }

        [Test]
        public void CoreMotor_SteadyStateStep_ZeroManagedAllocation()
        {
            CreateStaticBox(new float3(0f, -0.5f, 0f), new float3(1000f, 1f, 1000f));
            var shape = CreateShape(MotorShapeType.Capsule);
            var entity = MotorEntityFactory.CreateCharacter(
                _world.EntityManager,
                new float3(0f, 1.05f, 0f),
                90f,
                in shape,
                _defaultSettingsBlob
            );
            _world.EntityManager.SetComponentData(entity, new MotorInput { DesiredDirection = new float3(1f, 0f, 0f) });

            for (var i = 0; i < 20; i++)
            {
                StepOnce();
            }

            const int iterations = 200;
            GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                StepOnce();
            }

            var allocPerStep = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            TestContext.Out.WriteLine($"[Core ZeroAlloc] allocatedPerStep={allocPerStep:F4} bytes");
            Assert.That(allocPerStep, Is.LessThan(1.0), $"Allocated {allocPerStep:F4} bytes/step");
        }
    }
}
