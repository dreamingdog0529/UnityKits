using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Destruction.Tests
{
    [TestFixture]
    public sealed class DestructionPipelineTests
    {
        private const float FixedDt = 1f / 60f;
        private DestructionTestWorld _testWorld;

        [SetUp]
        public void SetUp()
        {
            _testWorld = new DestructionTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            _testWorld?.Dispose();
            _testWorld = null;
        }

        [Test]
        public void DestructionField_Sphere_AccumulatesStrainWithFalloffIgnoresOutsideAndDestroysRequest()
        {
            var inputs = new NativeArray<ChunkBuildInput>(3, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                    IsAnchor = true,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(1f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                    IsAnchor = true,
                };
                inputs[2] = new ChunkBuildInput
                {
                    LocalPosition = new float3(3f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                    IsAnchor = true,
                };

                handle = _testWorld.Track(
                    DestructionFactory.CreateCluster(_testWorld.EntityManager, inputs, ClusterCreationSettings.Default)
                );
            }
            finally
            {
                inputs.Dispose();
            }

            var requestEntity = _testWorld.EntityManager.CreateEntity();
            _testWorld.EntityManager.AddComponentData(
                requestEntity,
                DestructionFieldRequest.CreateSphere(
                    center: float3.zero,
                    radius: 2f,
                    strainAmount: 20f,
                    impulseStrength: 4f,
                    falloffExponent: 1f
                )
            );

            _testWorld.StepDestructionOnly(FixedDt);

            Assert.That(_testWorld.EntityManager.Exists(requestEntity), Is.False);

            var chunks = _testWorld.EntityManager.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].AccumulatedStrain, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(chunks[1].AccumulatedStrain, Is.GreaterThan(0f).And.LessThan(chunks[0].AccumulatedStrain));
            Assert.That(chunks[2].AccumulatedStrain, Is.EqualTo(0f));
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Attached));
        }

        [Test]
        public void DestructionField_Box_AccumulatesStrainWithFalloffIgnoresOutsideAndDestroysRequest()
        {
            var inputs = new NativeArray<ChunkBuildInput>(3, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                    IsAnchor = true,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0.8f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                };
                inputs[2] = new ChunkBuildInput
                {
                    LocalPosition = new float3(3f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.4f),
                    Mass = 1f,
                    StrainThreshold = 100f,
                };

                handle = _testWorld.Track(
                    DestructionFactory.CreateCluster(_testWorld.EntityManager, inputs, ClusterCreationSettings.Default)
                );
            }
            finally
            {
                inputs.Dispose();
            }

            var requestEntity = _testWorld.EntityManager.CreateEntity();
            _testWorld.EntityManager.AddComponentData(
                requestEntity,
                DestructionFieldRequest.CreateBox(
                    center: float3.zero,
                    rotation: quaternion.identity,
                    halfExtents: new float3(1.5f, 1f, 1f),
                    strainAmount: 20f,
                    impulseStrength: 4f,
                    falloffExponent: 1f
                )
            );

            _testWorld.StepDestructionOnly(FixedDt);

            Assert.That(_testWorld.EntityManager.Exists(requestEntity), Is.False);

            var chunks = _testWorld.EntityManager.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].AccumulatedStrain, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(chunks[1].AccumulatedStrain, Is.GreaterThan(0f).And.LessThan(chunks[0].AccumulatedStrain));
            Assert.That(chunks[2].AccumulatedStrain, Is.EqualTo(0f));
        }

        [Test]
        public void AnchoredTower_DestroyingMiddleChunk_DetachesMiddleAndTopLeavingBottomAttached()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 3, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 2f,
                    strainThreshold: 10f
                )
            );

            // Grid (1,3,1) centers: y=-1 (index 0, anchor), y=0 (index 1), y=1 (index 2).
            SpawnSphereField(center: float3.zero, radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var em = _testWorld.EntityManager;
            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));

            Assert.That(em.HasComponent<Parent>(chunks[0].ChunkEntity), Is.True);
            Assert.That(em.HasComponent<Parent>(chunks[1].ChunkEntity), Is.False);
            Assert.That(em.HasComponent<Parent>(chunks[2].ChunkEntity), Is.False);

            Assert.That(em.HasComponent<DebrisLifetime>(chunks[1].ChunkEntity), Is.True);
            Assert.That(em.HasComponent<DebrisLifetime>(chunks[2].ChunkEntity), Is.True);

            var cluster = em.GetComponentData<DestructibleCluster>(handle.ClusterEntity);
            Assert.That(cluster.RemainingMass, Is.EqualTo(2f).Within(1e-3f));
        }

        [Test]
        public void UnanchoredDynamicCluster_DetachingEndChunk_KeepsLargestComponentAndInheritsVelocityAndWorldPose()
        {
            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = false;
            settings.WorldPosition = new float3(10f, 5f, -3f);
            settings.WorldRotation = quaternion.identity;

            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(3, 1, 1),
                    new float3(1f, 1f, 1f),
                    settings,
                    anchorBottomLayer: false,
                    chunkMass: 2f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            var parentLinear = new float3(3f, 1f, -2f);
            var parentAngular = new float3(0f, 4f, 0f);
            em.SetComponentData(
                handle.ClusterEntity,
                new PhysicsVelocity { Linear = parentLinear, Angular = parentAngular }
            );

            // Index 2 is at local (+1, 0, 0) => world (11, 5, -3).
            var expectedWorldPos = settings.WorldPosition + new float3(1f, 0f, 0f);
            var expectedVelocity = parentLinear + math.cross(parentAngular, new float3(1f, 0f, 0f));

            SpawnSphereField(center: expectedWorldPos, radius: 0.4f, strainAmount: 50f, impulseStrength: 0f);
            _testWorld.StepDestructionOnly(FixedDt);

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));

            var detachedEntity = chunks[2].ChunkEntity;
            Assert.That(em.HasComponent<Parent>(detachedEntity), Is.False);

            var detachedTransform = em.GetComponentData<LocalTransform>(detachedEntity);
            Assert.That(detachedTransform.Position.x, Is.EqualTo(expectedWorldPos.x).Within(1e-3f));
            Assert.That(detachedTransform.Position.y, Is.EqualTo(expectedWorldPos.y).Within(1e-3f));
            Assert.That(detachedTransform.Position.z, Is.EqualTo(expectedWorldPos.z).Within(1e-3f));

            var detachedVelocity = em.GetComponentData<PhysicsVelocity>(detachedEntity);
            Assert.That(detachedVelocity.Linear.x, Is.EqualTo(expectedVelocity.x).Within(1e-2f));
            Assert.That(detachedVelocity.Linear.y, Is.EqualTo(expectedVelocity.y).Within(1e-2f));
            Assert.That(detachedVelocity.Linear.z, Is.EqualTo(expectedVelocity.z).Within(1e-2f));
            Assert.That(detachedVelocity.Angular.x, Is.EqualTo(parentAngular.x).Within(1e-2f));
            Assert.That(detachedVelocity.Angular.y, Is.EqualTo(parentAngular.y).Within(1e-2f));
            Assert.That(detachedVelocity.Angular.z, Is.EqualTo(parentAngular.z).Within(1e-2f));
        }

        [Test]
        public void BatchDetachment_RebuildsCompoundUpdatesMassAndRemovesColliderWhenAllDetached()
        {
            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = false;

            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(4, 1, 1),
                    new float3(1f, 1f, 1f),
                    settings,
                    anchorBottomLayer: false,
                    chunkMass: 2f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            var initialCollider = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;

            // Centers: -1.5 (0), -0.5 (1), +0.5 (2), +1.5 (3). Detach indices 2 and 3 in one frame.
            SpawnSphereField(center: new float3(1f, 0f, 0f), radius: 0.9f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[3].State, Is.EqualTo(ChunkState.Detached));

            var clusterAfterBatch = em.GetComponentData<DestructibleCluster>(handle.ClusterEntity);
            Assert.That(clusterAfterBatch.RemainingMass, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(em.HasComponent<RuntimeColliderCleanup>(handle.ClusterEntity), Is.True);

            var rebuiltCollider = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;
            Assert.That(rebuiltCollider.IsCreated, Is.True);
            Assert.That(rebuiltCollider != initialCollider, Is.True);

            unsafe
            {
                var compound = (CompoundCollider*)rebuiltCollider.GetUnsafePtr();
                Assert.That(compound->Type, Is.EqualTo(ColliderType.Compound));
                Assert.That(compound->NumChildren, Is.EqualTo(2));
            }

            var updatedMass = em.GetComponentData<PhysicsMass>(handle.ClusterEntity);
            Assert.That(updatedMass.InverseMass, Is.EqualTo(1f / 4f).Within(1e-3f));

            // Detach remaining chunks.
            SpawnSphereField(center: float3.zero, radius: 5f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            for (var i = 0; i < chunks.Length; i++)
            {
                Assert.That(chunks[i].State, Is.EqualTo(ChunkState.Detached));
            }

            var clusterEmpty = em.GetComponentData<DestructibleCluster>(handle.ClusterEntity);
            Assert.That(clusterEmpty.RemainingMass, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(em.HasComponent<PhysicsCollider>(handle.ClusterEntity), Is.False);
        }

        [Test]
        public void SequentialDetachments_DeferredDisposalOfRuntimeCompoundCollidersHasNoErrorsOrLeaks()
        {
            using var isolatedWorld = new DestructionTestWorld("SequentialDetachLeakCheckWorld");
            var em = isolatedWorld.EntityManager;

            var inputs = new NativeArray<ChunkBuildInput>(4, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                for (var i = 0; i < 4; i++)
                {
                    inputs[i] = new ChunkBuildInput
                    {
                        LocalPosition = new float3(i, 0f, 0f),
                        LocalRotation = quaternion.identity,
                        HalfExtents = new float3(0.5f),
                        Mass = 1f,
                        StrainThreshold = 10f,
                        IsAnchor = i == 0,
                    };
                }

                handle = isolatedWorld.Track(
                    DestructionFactory.CreateCluster(em, inputs, ClusterCreationSettings.Default)
                );
            }
            finally
            {
                inputs.Dispose();
            }

            var initialCollider = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;

            // Step 1: detach index 3.
            SpawnSphereField(em, center: new float3(3f, 0f, 0f), radius: 0.4f, strainAmount: 50f);
            isolatedWorld.StepDestructionOnly(FixedDt);
            var collider1 = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;
            Assert.That(collider1 != initialCollider, Is.True);

            // Step 2: detach index 2 (collider1 scheduled for deferred disposal).
            SpawnSphereField(em, center: new float3(2f, 0f, 0f), radius: 0.4f, strainAmount: 50f);
            isolatedWorld.StepDestructionOnly(FixedDt);
            var collider2 = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;
            Assert.That(collider2 != collider1, Is.True);

            // Step 3: detach index 1 (collider2 scheduled for deferred disposal).
            SpawnSphereField(em, center: new float3(1f, 0f, 0f), radius: 0.4f, strainAmount: 50f);
            isolatedWorld.StepDestructionOnly(FixedDt);
            var collider3 = em.GetComponentData<PhysicsCollider>(handle.ClusterEntity).Value;
            Assert.That(collider3 != collider2, Is.True);

            // Extra step to flush any deferred disposal queues.
            isolatedWorld.StepDestructionOnly(FixedDt);

            Assert.That(em.HasComponent<RuntimeColliderCleanup>(handle.ClusterEntity), Is.True);
            Assert.That(
                em.GetComponentData<RuntimeColliderCleanup>(handle.ClusterEntity).Collider == collider3,
                Is.True
            );

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[3].State, Is.EqualTo(ChunkState.Detached));

            Assert.DoesNotThrow(() => isolatedWorld.Dispose());
        }

        [Test]
        public void DebrisCleanup_MakeStatic_SettlesAndRemovesVelocityAndMassAfterSleepDuration()
        {
            var debris = CreateDebrisEntity(
                restBehavior: DebrisRestBehavior.MakeStatic,
                maxLifetime: 10f,
                sleepSpeedThreshold: 0.2f,
                sleepAngularThreshold: 0.3f,
                sleepDuration: 0.5f,
                linearVelocity: new float3(0.05f, 0f, 0f)
            );

            for (var i = 0; i < 4; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            var em = _testWorld.EntityManager;
            Assert.That(em.Exists(debris), Is.True);
            Assert.That(em.GetComponentData<DebrisLifetime>(debris).IsSettled, Is.EqualTo((byte)0));
            Assert.That(em.HasComponent<PhysicsVelocity>(debris), Is.True);

            for (var i = 0; i < 2; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(em.Exists(debris), Is.True);
            Assert.That(em.GetComponentData<DebrisLifetime>(debris).IsSettled, Is.EqualTo((byte)1));
            Assert.That(em.HasComponent<PhysicsVelocity>(debris), Is.False);
            Assert.That(em.HasComponent<PhysicsMass>(debris), Is.False);
        }

        [Test]
        public void DebrisCleanup_DestroyMode_DestroysDebrisAfterSleepDuration()
        {
            var debris = CreateDebrisEntity(
                restBehavior: DebrisRestBehavior.Destroy,
                maxLifetime: 10f,
                sleepSpeedThreshold: 0.2f,
                sleepAngularThreshold: 0.3f,
                sleepDuration: 0.5f,
                linearVelocity: new float3(0.05f, 0f, 0f)
            );

            for (var i = 0; i < 4; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(_testWorld.EntityManager.Exists(debris), Is.True);

            for (var i = 0; i < 2; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(_testWorld.EntityManager.Exists(debris), Is.False);
        }

        [Test]
        public void DebrisCleanup_ExceedingMaxLifetime_DestroysActiveDebris()
        {
            var debris = CreateDebrisEntity(
                restBehavior: DebrisRestBehavior.MakeStatic,
                maxLifetime: 0.5f,
                sleepSpeedThreshold: 0.2f,
                sleepAngularThreshold: 0.3f,
                sleepDuration: 5f,
                linearVelocity: new float3(10f, 0f, 0f)
            );

            for (var i = 0; i < 4; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(_testWorld.EntityManager.Exists(debris), Is.True);

            for (var i = 0; i < 2; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(_testWorld.EntityManager.Exists(debris), Is.False);
        }

        [Test]
        public void CollisionDamage_HighSpeedProjectileBox_AccumulatesStrainAndDetachesHitChunk()
        {
            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = true;
            settings.CollisionDamageScale = 1f;
            settings.MinimumCollisionImpulse = 0.5f;

            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 3, 1),
                    new float3(1f, 1f, 1f),
                    settings,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 5f
                )
            );

            // Top chunk (index 2) is at (0, 1, 0). Fire a heavy high-speed box at it along +X.
            _testWorld.CreateDynamicProjectileBox(
                position: new float3(-2f, 1f, 0f),
                halfExtents: new float3(0.4f, 0.4f, 0.4f),
                mass: 10f,
                linearVelocity: new float3(25f, 0f, 0f),
                gravityFactor: 0f
            );

            for (var i = 0; i < 15; i++)
            {
                _testWorld.StepWithPhysics(FixedDt);
            }

            var chunks = _testWorld.EntityManager.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[2].AccumulatedStrain, Is.GreaterThan(0f));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
        }

        [Test]
        public void AnchoredCluster_DestroyingAllAnchors_DetachesAllRemainingChunks()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 3, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 10f
                )
            );

            // Bottom anchor is at (0, -1, 0). Destroy only the anchor.
            SpawnSphereField(center: new float3(0f, -1f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var em = _testWorld.EntityManager;
            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(em.HasComponent<PhysicsCollider>(handle.ClusterEntity), Is.False);
        }

        [Test]
        public void RotatedDynamicCluster_MovingWithPhysics_DetachesAtLatestWorldPoseWithWorldAngularVelocity()
        {
            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = false;
            settings.WorldPosition = new float3(0f, 0f, 0f);
            settings.WorldRotation = quaternion.RotateY(math.PI * 0.5f);

            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(3, 1, 1),
                    new float3(1f, 1f, 1f),
                    settings,
                    anchorBottomLayer: false,
                    chunkMass: 1f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            em.AddComponentData(handle.ClusterEntity, new PhysicsGravityFactor { Value = 0f });
            em.SetComponentData(
                handle.ClusterEntity,
                new PhysicsVelocity { Linear = new float3(6f, 0f, 0f), Angular = new float3(0f, 2f, 0f) }
            );

            // Advance physics first so LocalTransform moves while child LocalToWorld remains stale.
            for (var i = 0; i < 5; i++)
            {
                _testWorld.StepWithPhysics(FixedDt);
            }

            var clusterTransformBefore = em.GetComponentData<LocalTransform>(handle.ClusterEntity);
            Assert.That(clusterTransformBefore.Position.x, Is.GreaterThan(0.3f));

            ref var nodes = ref em.GetComponentData<DestructibleCluster>(handle.ClusterEntity).Graph.Value.Nodes;
            var targetWorldPos = clusterTransformBefore.TransformPoint(nodes[2].LocalPosition);

            SpawnSphereField(center: targetWorldPos, radius: 0.4f, strainAmount: 50f, impulseStrength: 0f);
            _testWorld.StepDestructionOnly(FixedDt);

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));

            var detachedEntity = chunks[2].ChunkEntity;
            var detachedTransform = em.GetComponentData<LocalTransform>(detachedEntity);
            Assert.That(math.distance(detachedTransform.Position, targetWorldPos), Is.LessThan(1e-3f));

            var detachedVel = em.GetComponentData<PhysicsVelocity>(detachedEntity);
            Assert.That(math.length(detachedVel.Linear), Is.GreaterThan(1f));
            Assert.That(math.length(detachedVel.Angular), Is.GreaterThan(0.5f));
        }

        [Test]
        public void ExternalClusterDestruction_CleansUpRuntimeCompoundColliderViaCleanupComponent()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 3, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            SpawnSphereField(center: new float3(0f, 1f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            Assert.That(em.HasComponent<RuntimeColliderCleanup>(handle.ClusterEntity), Is.True);

            em.DestroyEntity(handle.ClusterEntity);
            // Step 1 queues orphaned RuntimeColliderCleanup for disposal and removes the cleanup component.
            _testWorld.StepDestructionOnly(FixedDt);
            // Step 2 disposes the queued collider.
            _testWorld.StepDestructionOnly(FixedDt);

            Assert.That(em.Exists(handle.ClusterEntity), Is.False);
        }

        [Test]
        public void DestructionField_ZeroFalloffCenterFallbackAndNanInputs_HandledSafely()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 1, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 100f
                )
            );

            var em = _testWorld.EntityManager;

            // NaN request must be ignored without corrupting strain.
            var nanRequest = em.CreateEntity();
            em.AddComponentData(
                nanRequest,
                new DestructionFieldRequest
                {
                    Shape = DestructionFieldShape.Sphere,
                    Center = float3.zero,
                    Rotation = quaternion.identity,
                    Radius = float.NaN,
                    StrainAmount = float.NaN,
                    ImpulseStrength = float.NaN,
                    FalloffExponent = 1f,
                }
            );

            // Center-aligned request with FalloffExponent == 0 uses math.up() fallback and full magnitude.
            SpawnSphereField(
                center: float3.zero,
                radius: 1f,
                strainAmount: 15f,
                impulseStrength: 5f,
                falloffExponent: 0f
            );
            _testWorld.StepDestructionOnly(FixedDt);

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(math.isfinite(chunks[0].AccumulatedStrain), Is.True);
            Assert.That(chunks[0].AccumulatedStrain, Is.EqualTo(15f).Within(1e-3f));
            Assert.That(chunks[0].AccumulatedLinearImpulse.y, Is.EqualTo(5f).Within(1e-3f));
        }

        [Test]
        public void DebrisCleanup_Reacceleration_ResetsLowSpeedTimer()
        {
            var debris = CreateDebrisEntity(
                restBehavior: DebrisRestBehavior.MakeStatic,
                maxLifetime: 10f,
                sleepSpeedThreshold: 0.2f,
                sleepAngularThreshold: 0.3f,
                sleepDuration: 0.5f,
                linearVelocity: new float3(0.05f, 0f, 0f)
            );

            for (var i = 0; i < 4; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            var em = _testWorld.EntityManager;
            Assert.That(em.GetComponentData<DebrisLifetime>(debris).LowSpeedElapsed, Is.GreaterThan(0.35f));

            em.SetComponentData(debris, new PhysicsVelocity { Linear = new float3(5f, 0f, 0f), Angular = float3.zero });
            _testWorld.StepDestructionOnly(0.1f);

            var lifetime = em.GetComponentData<DebrisLifetime>(debris);
            Assert.That(lifetime.LowSpeedElapsed, Is.EqualTo(0f));
            Assert.That(lifetime.IsSettled, Is.EqualTo((byte)0));
            Assert.That(em.HasComponent<PhysicsVelocity>(debris), Is.True);
        }

        [Test]
        public void PartialClusterDetachment_SpawnsDynamicSubClusterWithInheritedPoseAndEdges()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 4, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 2f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            var initialChunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var chunk1Entity = initialChunks[1].ChunkEntity;
            var chunk2Entity = initialChunks[2].ChunkEntity;
            var chunk3Entity = initialChunks[3].ChunkEntity;

            // Grid (1,4,1) centers: y=-1.5 (0, anchor), y=-0.5 (1), y=0.5 (2), y=1.5 (3).
            SpawnSphereField(center: new float3(0f, -0.5f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var parentChunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(parentChunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(parentChunks[1].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(parentChunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(parentChunks[3].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(
                em.GetComponentData<DestructibleCluster>(handle.ClusterEntity).RemainingMass,
                Is.EqualTo(2f).Within(1e-3f)
            );

            Assert.That(em.HasComponent<Parent>(chunk1Entity), Is.False);
            Assert.That(em.HasComponent<DebrisLifetime>(chunk1Entity), Is.True);

            var subClusterEntity = FindSingleSubCluster(em, handle.ClusterEntity);
            Assert.That(subClusterEntity, Is.Not.EqualTo(Entity.Null));

            var parentCluster = em.GetComponentData<DestructibleCluster>(handle.ClusterEntity);
            var subCluster = em.GetComponentData<DestructibleCluster>(subClusterEntity);
            Assert.That(subCluster.Graph == parentCluster.Graph, Is.True);
            Assert.That(subCluster.IsStaticCluster, Is.EqualTo((byte)0));
            Assert.That(subCluster.IgnoreAnchors, Is.EqualTo((byte)1));
            Assert.That(subCluster.InitialTotalMass, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(subCluster.RemainingMass, Is.EqualTo(4f).Within(1e-3f));

            Assert.That(em.HasComponent<DebrisLifetime>(subClusterEntity), Is.True);
            Assert.That(em.HasComponent<RuntimeColliderCleanup>(subClusterEntity), Is.True);
            Assert.That(em.HasComponent<PhysicsVelocity>(subClusterEntity), Is.True);
            Assert.That(em.HasComponent<PhysicsMass>(subClusterEntity), Is.True);

            var subCollider = em.GetComponentData<PhysicsCollider>(subClusterEntity).Value;
            Assert.That(subCollider.IsCreated, Is.True);
            unsafe
            {
                var compound = (CompoundCollider*)subCollider.GetUnsafePtr();
                Assert.That(compound->Type, Is.EqualTo(ColliderType.Compound));
                Assert.That(compound->NumChildren, Is.EqualTo(2));
            }

            var subChunks = em.GetBuffer<ClusterChunkElement>(subClusterEntity);
            Assert.That(subChunks.Length, Is.EqualTo(4));
            Assert.That(subChunks[0].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(subChunks[0].ChunkEntity, Is.EqualTo(Entity.Null));
            Assert.That(subChunks[1].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(subChunks[1].ChunkEntity, Is.EqualTo(Entity.Null));
            Assert.That(subChunks[2].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(subChunks[2].ChunkEntity, Is.EqualTo(chunk2Entity));
            Assert.That(subChunks[3].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(subChunks[3].ChunkEntity, Is.EqualTo(chunk3Entity));

            Assert.That(em.GetComponentData<Parent>(chunk2Entity).Value, Is.EqualTo(subClusterEntity));
            Assert.That(em.GetComponentData<Parent>(chunk3Entity).Value, Is.EqualTo(subClusterEntity));
            Assert.That(em.GetComponentData<ChunkTag>(chunk2Entity).ClusterEntity, Is.EqualTo(subClusterEntity));
            Assert.That(em.GetComponentData<ChunkTag>(chunk2Entity).ChunkIndex, Is.EqualTo(2));
            Assert.That(em.GetComponentData<ChunkTag>(chunk3Entity).ClusterEntity, Is.EqualTo(subClusterEntity));
            Assert.That(em.GetComponentData<ChunkTag>(chunk3Entity).ChunkIndex, Is.EqualTo(3));

            var subEdges = em.GetBuffer<ActiveEdgeElement>(subClusterEntity);
            var activeEdgeCount = 0;
            for (var i = 0; i < subEdges.Length; i++)
            {
                if (subEdges[i].IsActive != 0)
                {
                    activeEdgeCount++;
                }
            }

            Assert.That(activeEdgeCount, Is.EqualTo(1));
        }

        [Test]
        public void SubCluster_SecondaryDestruction_BreaksIntoSingleDebrisAndRebuildsCollider()
        {
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 5, 1),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 2f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            var initialChunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var chunk4Entity = initialChunks[4].ChunkEntity;

            // Grid (1,5,1) centers: y=-2 (0, anchor), y=-1 (1), y=0 (2), y=1 (3), y=2 (4).
            SpawnSphereField(center: new float3(0f, -1f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var subClusterEntity = FindSingleSubCluster(em, handle.ClusterEntity);
            Assert.That(subClusterEntity, Is.Not.EqualTo(Entity.Null));
            var initialSubCollider = em.GetComponentData<PhysicsCollider>(subClusterEntity).Value;

            // Secondary destruction on chunk 4 (y=2) inside the sub-cluster.
            SpawnSphereField(center: new float3(0f, 2f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var subChunks = em.GetBuffer<ClusterChunkElement>(subClusterEntity);
            Assert.That(subChunks[2].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(subChunks[3].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(subChunks[4].State, Is.EqualTo(ChunkState.Detached));

            Assert.That(em.HasComponent<Parent>(chunk4Entity), Is.False);
            Assert.That(em.HasComponent<DebrisLifetime>(chunk4Entity), Is.True);

            var subCluster = em.GetComponentData<DestructibleCluster>(subClusterEntity);
            Assert.That(subCluster.RemainingMass, Is.EqualTo(4f).Within(1e-3f));

            var rebuiltSubCollider = em.GetComponentData<PhysicsCollider>(subClusterEntity).Value;
            Assert.That(rebuiltSubCollider.IsCreated, Is.True);
            Assert.That(rebuiltSubCollider != initialSubCollider, Is.True);
            unsafe
            {
                var compound = (CompoundCollider*)rebuiltSubCollider.GetUnsafePtr();
                Assert.That(compound->Type, Is.EqualTo(ColliderType.Compound));
                Assert.That(compound->NumChildren, Is.EqualTo(2));
            }
        }

        [Test]
        public void CreateGridCluster_SharesSingleBoxColliderAcrossAllChunks()
        {
            using var isolatedWorld = new DestructionTestWorld("SharedBoxColliderWorld");
            var em = isolatedWorld.EntityManager;
            var handle = isolatedWorld.Track(
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(3, 3, 3),
                    new float3(1f, 1f, 1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true
                )
            );

            Assert.That(handle.OwnedColliderCount, Is.EqualTo(2));

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks.Length, Is.EqualTo(27));
            var sharedCollider = chunks[0].ChunkCollider;
            Assert.That(sharedCollider.IsCreated, Is.True);

            for (var i = 1; i < chunks.Length; i++)
            {
                Assert.That(chunks[i].ChunkCollider == sharedCollider, Is.True);
            }

            // Detach a top corner chunk (1, 1, 1) and verify it uses the shared collider.
            SpawnSphereField(em, center: new float3(1f, 1f, 1f), radius: 0.4f, strainAmount: 50f);
            isolatedWorld.StepDestructionOnly(FixedDt);

            chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var detachedChunkEntity = chunks[26].ChunkEntity;
            Assert.That(chunks[26].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(em.GetComponentData<PhysicsCollider>(detachedChunkEntity).Value == sharedCollider, Is.True);

            Assert.DoesNotThrow(() => isolatedWorld.Dispose());
        }

        [Test]
        public void ConvexColliderCluster_DetachesWithCustomConvexColliderWithoutDoubleDispose()
        {
            using var isolatedWorld = new DestructionTestWorld("ConvexColliderWorld");
            var em = isolatedWorld.EntityManager;
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();

            var insufficientVertices = new NativeArray<float3>(3, Allocator.Temp);
            try
            {
                insufficientVertices[0] = new float3(0f, 0f, 0f);
                insufficientVertices[1] = new float3(1f, 0f, 0f);
                insufficientVertices[2] = new float3(0f, 1f, 0f);
                var invalidConvex = DestructibleGraphBuilder.CreateChunkConvexCollider(
                    insufficientVertices,
                    CollisionFilter.Default,
                    material
                );
                Assert.That(invalidConvex.IsCreated, Is.False);
            }
            finally
            {
                insufficientVertices.Dispose();
            }

            var tetraVertices = new NativeArray<float3>(4, Allocator.Temp);
            BlobAssetReference<Collider> customConvex;
            try
            {
                tetraVertices[0] = new float3(-0.5f, -0.5f, -0.5f);
                tetraVertices[1] = new float3(0.5f, -0.5f, -0.5f);
                tetraVertices[2] = new float3(0f, -0.5f, 0.5f);
                tetraVertices[3] = new float3(0f, 0.5f, 0f);
                customConvex = isolatedWorld.TrackBlob(
                    DestructibleGraphBuilder.CreateChunkConvexCollider(tetraVertices, CollisionFilter.Default, material)
                );
            }
            finally
            {
                tetraVertices.Dispose();
            }

            Assert.That(customConvex.IsCreated, Is.True);

            var inputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                    IsAnchor = true,
                    CustomCollider = customConvex,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 1f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                    IsAnchor = false,
                    CustomCollider = customConvex,
                };

                handle = isolatedWorld.Track(
                    DestructionFactory.CreateCluster(em, inputs, ClusterCreationSettings.Default)
                );
            }
            finally
            {
                inputs.Dispose();
            }

            Assert.That(handle.OwnedColliderCount, Is.EqualTo(1));

            SpawnSphereField(em, center: new float3(0f, 1f, 0f), radius: 0.4f, strainAmount: 50f);
            isolatedWorld.StepDestructionOnly(FixedDt);

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));
            Assert.That(chunks[1].State, Is.EqualTo(ChunkState.Detached));

            var detachedCollider = em.GetComponentData<PhysicsCollider>(chunks[1].ChunkEntity).Value;
            Assert.That(detachedCollider == customConvex, Is.True);
            unsafe
            {
                Assert.That(detachedCollider.Value.Type, Is.EqualTo(ColliderType.Convex));
            }

            Assert.DoesNotThrow(() => isolatedWorld.Dispose());
        }

        [Test]
        public void SubCluster_DebrisLifetimeExpiration_DestroysSubClusterAttachedChunksAndCleansUpCollider()
        {
            var settings = ClusterCreationSettings.Default;
            settings.DebrisMaxLifetime = 0.5f;
            settings.DebrisSleepDuration = 10f;

            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    _testWorld.EntityManager,
                    new int3(1, 4, 1),
                    new float3(1f, 1f, 1f),
                    settings,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 10f
                )
            );

            var em = _testWorld.EntityManager;
            var initialChunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var chunk0Entity = initialChunks[0].ChunkEntity;
            var chunk2Entity = initialChunks[2].ChunkEntity;
            var chunk3Entity = initialChunks[3].ChunkEntity;

            SpawnSphereField(center: new float3(0f, -0.5f, 0f), radius: 0.4f, strainAmount: 50f);
            _testWorld.StepDestructionOnly(FixedDt);

            var subClusterEntity = FindSingleSubCluster(em, handle.ClusterEntity);
            Assert.That(subClusterEntity, Is.Not.EqualTo(Entity.Null));

            for (var i = 0; i < 6; i++)
            {
                _testWorld.StepDestructionOnly(0.1f);
            }

            Assert.That(em.Exists(chunk0Entity), Is.True);
            Assert.That(em.Exists(chunk2Entity), Is.False);
            Assert.That(em.Exists(chunk3Entity), Is.False);

            // Flush orphaned RuntimeColliderCleanup removal and deferred collider disposal.
            _testWorld.StepDestructionOnly(FixedDt);
            _testWorld.StepDestructionOnly(FixedDt);

            Assert.That(em.Exists(subClusterEntity), Is.False);
        }

        [Test]
        public void PartialClusterDetachment_MultipleDisconnectedGroups_SpawnsDistinctSubClustersInSameFrame()
        {
            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = true;

            var em = _testWorld.EntityManager;
            var inputs = new NativeArray<ChunkBuildInput>(7, Allocator.Temp);
            RuntimeClusterHandle anchoredHandle;
            try
            {
                for (var i = 0; i < 7; i++)
                {
                    inputs[i] = new ChunkBuildInput
                    {
                        LocalPosition = new float3(i - 3, 0f, 0f),
                        LocalRotation = quaternion.identity,
                        HalfExtents = new float3(0.5f),
                        Mass = 1f,
                        StrainThreshold = 10f,
                        IsAnchor = i == 3,
                    };
                }

                anchoredHandle = _testWorld.Track(DestructionFactory.CreateCluster(em, inputs, settings));
            }
            finally
            {
                inputs.Dispose();
            }

            SpawnSphereField(new float3(-1f, 0f, 0f), 0.4f, 50f);
            SpawnSphereField(new float3(1f, 0f, 0f), 0.4f, 50f);

            _testWorld.StepDestructionOnly(FixedDt);

            using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
            using var clusterEntities = clusterQuery.ToEntityArray(Allocator.Temp);

            var subClusterCount = 0;
            for (var i = 0; i < clusterEntities.Length; i++)
            {
                if (clusterEntities[i] == anchoredHandle.ClusterEntity)
                {
                    continue;
                }

                subClusterCount++;
                var subCluster = em.GetComponentData<DestructibleCluster>(clusterEntities[i]);
                Assert.That(subCluster.IgnoreAnchors, Is.EqualTo((byte)1));
                var subChunks = em.GetBuffer<ClusterChunkElement>(clusterEntities[i]);
                var attachedInSub = 0;
                for (var c = 0; c < subChunks.Length; c++)
                {
                    if (subChunks[c].State == ChunkState.Attached)
                    {
                        attachedInSub++;
                    }
                }

                Assert.That(attachedInSub, Is.EqualTo(2));
            }

            Assert.That(subClusterCount, Is.EqualTo(2));
        }

        [Test]
        public void ConvexCollider_NonFiniteVertices_ReturnsNullReference()
        {
            var vertices = new NativeArray<float3>(4, Allocator.Temp);
            try
            {
                vertices[0] = new float3(0f, 0f, 0f);
                vertices[1] = new float3(1f, 0f, 0f);
                vertices[2] = new float3(0f, 1f, 0f);
                vertices[3] = new float3(float.NaN, 0f, 1f);

                var collider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                    vertices,
                    CollisionFilter.Default,
                    DestructibleGraphBuilder.CreateCollisionEventMaterial()
                );

                Assert.That(collider.IsCreated, Is.False);
            }
            finally
            {
                vertices.Dispose();
            }
        }

        [Test]
        public void DynamicCluster_PartialDetachment_UpdatesParentVelocityForNewCenterOfMass()
        {
            const float chunkHalfExtent = 0.5f;
            const float chunkMass = 1f;
            const float strainThreshold = 10f;
            const float detachFieldRadius = 0.4f;
            const float detachFieldStrain = 50f;
            const float clusterRotationYRadians = 0.7f;
            const float clusterRotationZRadians = 0.4f;
            var initialLinear = new float3(1f, 2f, -0.5f);
            var initialWorldAngular = new float3(1.5f, -2f, 3f);

            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = false;
            settings.WorldRotation = math.normalizesafe(
                math.mul(quaternion.RotateY(clusterRotationYRadians), quaternion.RotateZ(clusterRotationZRadians))
            );

            var em = _testWorld.EntityManager;
            var inputs = new NativeArray<ChunkBuildInput>(4, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                var halfExtents = new float3(chunkHalfExtent);
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = chunkMass,
                    StrainThreshold = strainThreshold,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(1f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = chunkMass,
                    StrainThreshold = strainThreshold,
                };
                inputs[2] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 1f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = chunkMass,
                    StrainThreshold = strainThreshold,
                };
                inputs[3] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 2f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = chunkMass,
                    StrainThreshold = strainThreshold,
                };
                handle = _testWorld.Track(DestructionFactory.CreateCluster(em, inputs, settings));
            }
            finally
            {
                inputs.Dispose();
            }

            var clusterTransform = em.GetComponentData<LocalTransform>(handle.ClusterEntity);
            var initialMass = em.GetComponentData<PhysicsMass>(handle.ClusterEntity);
            var initialComWorld = clusterTransform.TransformPoint(initialMass.CenterOfMass);
            var initialInertiaWorldRot = math.normalizesafe(
                math.mul(clusterTransform.Rotation, initialMass.InertiaOrientation)
            );
            var initialLocalAngular = math.rotate(math.inverse(initialInertiaWorldRot), initialWorldAngular);

            em.SetComponentData(
                handle.ClusterEntity,
                new PhysicsVelocity { Linear = initialLinear, Angular = initialLocalAngular }
            );

            var detachWorldPos = clusterTransform.TransformPoint(new float3(1f, 0f, 0f));
            SpawnSphereField(center: detachWorldPos, radius: detachFieldRadius, strainAmount: detachFieldStrain);
            _testWorld.StepDestructionOnly(FixedDt);

            var updatedMass = em.GetComponentData<PhysicsMass>(handle.ClusterEntity);
            var updatedVelocity = em.GetComponentData<PhysicsVelocity>(handle.ClusterEntity);
            var updatedComWorld = clusterTransform.TransformPoint(updatedMass.CenterOfMass);
            var expectedLinear = initialLinear + math.cross(initialWorldAngular, updatedComWorld - initialComWorld);

            Assert.That(math.length(updatedComWorld - initialComWorld), Is.GreaterThan(0.1f));
            Assert.That(
                math.abs(math.dot(initialMass.InertiaOrientation.value, updatedMass.InertiaOrientation.value)),
                Is.LessThan(0.999f)
            );
            Assert.That(updatedVelocity.Linear.x, Is.EqualTo(expectedLinear.x).Within(1e-3f));
            Assert.That(updatedVelocity.Linear.y, Is.EqualTo(expectedLinear.y).Within(1e-3f));
            Assert.That(updatedVelocity.Linear.z, Is.EqualTo(expectedLinear.z).Within(1e-3f));

            var updatedInertiaWorldRot = math.normalizesafe(
                math.mul(clusterTransform.Rotation, updatedMass.InertiaOrientation)
            );
            var updatedWorldAngular = math.rotate(updatedInertiaWorldRot, updatedVelocity.Angular);
            Assert.That(updatedWorldAngular.x, Is.EqualTo(initialWorldAngular.x).Within(1e-3f));
            Assert.That(updatedWorldAngular.y, Is.EqualTo(initialWorldAngular.y).Within(1e-3f));
            Assert.That(updatedWorldAngular.z, Is.EqualTo(initialWorldAngular.z).Within(1e-3f));
        }

        [Test]
        public void CollisionDamage_DynamicClusterImpact_DoesNotDoubleApplyImpulse()
        {
            const float highStrainThreshold = 1000f;
            const float collisionDamageScale = 1f;
            const float minimumCollisionImpulse = 0.5f;
            const float projectileHalfExtent = 0.4f;
            const float projectileMass = 10f;
            const float projectileSpeed = 20f;
            const int impactSteps = 15;

            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = false;
            settings.CollisionDamageScale = collisionDamageScale;
            settings.MinimumCollisionImpulse = minimumCollisionImpulse;

            var em = _testWorld.EntityManager;
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(1, 2, 1),
                    new float3(1f),
                    settings,
                    anchorBottomLayer: false,
                    chunkMass: 1f,
                    strainThreshold: highStrainThreshold
                )
            );

            _testWorld.CreateDynamicProjectileBox(
                position: new float3(-2f, 0.5f, 0f),
                halfExtents: new float3(projectileHalfExtent),
                mass: projectileMass,
                linearVelocity: new float3(projectileSpeed, 0f, 0f),
                gravityFactor: 0f
            );

            for (var i = 0; i < impactSteps; i++)
            {
                _testWorld.StepWithPhysics(FixedDt);
            }

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var totalStrain = 0f;
            for (var i = 0; i < chunks.Length; i++)
            {
                totalStrain += chunks[i].AccumulatedStrain;
                Assert.That(math.length(chunks[i].AccumulatedLinearImpulse), Is.EqualTo(0f).Within(1e-5f));
            }

            Assert.That(totalStrain, Is.GreaterThan(0f));
        }

        [Test]
        public unsafe void CreateGridCluster_BoxCollider_AppliesClearanceInset()
        {
            const float chunkSize = 0.8f;
            const float tinyHalfExtent = 0.01f;
            var em = _testWorld.EntityManager;
            var handle = _testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(2, 1, 1),
                    new float3(chunkSize),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true
                )
            );

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var chunkCollider = chunks[0].ChunkCollider;
            Assert.That(chunkCollider.IsCreated, Is.True);

            var boxCollider = (Unity.Physics.BoxCollider*)chunkCollider.GetUnsafePtr();
            var expectedSize = chunkSize - (DestructionConstants.ChunkColliderInset * 2f);
            Assert.That(boxCollider->Size.x, Is.EqualTo(expectedSize).Within(1e-5f));
            Assert.That(boxCollider->Size.y, Is.EqualTo(expectedSize).Within(1e-5f));
            Assert.That(boxCollider->Size.z, Is.EqualTo(expectedSize).Within(1e-5f));

            var tinyInset = DestructibleGraphBuilder.ComputeInsetHalfExtents(new float3(tinyHalfExtent));
            var expectedTiny = tinyHalfExtent * (1f - DestructionConstants.MaxChunkColliderInsetRatio);
            Assert.That(tinyInset.x, Is.EqualTo(expectedTiny).Within(1e-6f));

            var minClamped = DestructibleGraphBuilder.ComputeInsetHalfExtents(
                new float3(DestructionConstants.MinColliderExtent, float.NaN, float.PositiveInfinity)
            );
            Assert.That(minClamped.x, Is.EqualTo(DestructionConstants.MinColliderExtent).Within(1e-6f));
            Assert.That(minClamped.y, Is.EqualTo(DestructionConstants.MinColliderExtent).Within(1e-6f));
            Assert.That(minClamped.z, Is.EqualTo(DestructionConstants.MinColliderExtent).Within(1e-6f));
        }

        [Test]
        public void CreateCluster_FaultAfterChunkEntityCreated_RollsBackEntitiesKeepsBorrowedColliderAndExistingEntities()
        {
            AssertCreateClusterRollbackOnFault(ClusterCreationFaultPoint.AfterChunkEntityCreated);
        }

        [Test]
        public void CreateCluster_FaultAfterCompoundColliderCreated_RollsBackEntitiesKeepsBorrowedColliderAndExistingEntities()
        {
            AssertCreateClusterRollbackOnFault(ClusterCreationFaultPoint.AfterCompoundColliderCreated);
        }

        [Test]
        public void CreateCluster_FaultAfterPhysicsColliderAdded_RollsBackEntitiesKeepsBorrowedColliderAndExistingEntities()
        {
            AssertCreateClusterRollbackOnFault(ClusterCreationFaultPoint.AfterPhysicsColliderAdded);
        }

        [Test]
        public void CreateGridCluster_FaultAfterPhysicsColliderAdded_RollsBackEntitiesAndKeepsExistingEntities()
        {
            var em = _testWorld.EntityManager;
            var existingPosition = new float3(-4f, 2f, 1f);
            var existingVelocity = new float3(0.5f, 0f, -0.25f);
            var existingEntity = _testWorld.CreateDynamicProjectileBox(
                position: existingPosition,
                halfExtents: new float3(0.5f),
                mass: 3f,
                linearVelocity: existingVelocity,
                gravityFactor: 0f
            );
            var existingCollider = em.GetComponentData<PhysicsCollider>(existingEntity).Value;
            var baselineEntityCount = em.UniversalQuery.CalculateEntityCount();
            const string expectedMessage = "Injected grid cluster creation failure.";

            var thrown = Assert.Throws<InvalidOperationException>(() =>
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(2, 2, 1),
                    new float3(1f),
                    ClusterCreationSettings.Default,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: 10f,
                    faultInjector: point =>
                    {
                        if (point == ClusterCreationFaultPoint.AfterPhysicsColliderAdded)
                        {
                            throw new InvalidOperationException(expectedMessage);
                        }
                    }
                )
            );

            Assert.That(thrown.Message, Is.EqualTo(expectedMessage));
            Assert.That(em.UniversalQuery.CalculateEntityCount(), Is.EqualTo(baselineEntityCount));

            using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
            using var chunkQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ChunkTag>());
            Assert.That(clusterQuery.CalculateEntityCount(), Is.EqualTo(0));
            Assert.That(chunkQuery.CalculateEntityCount(), Is.EqualTo(0));

            Assert.That(em.Exists(existingEntity), Is.True);
            Assert.That(em.GetComponentData<LocalTransform>(existingEntity).Position, Is.EqualTo(existingPosition));
            Assert.That(em.GetComponentData<PhysicsVelocity>(existingEntity).Linear, Is.EqualTo(existingVelocity));
            Assert.That(em.GetComponentData<PhysicsCollider>(existingEntity).Value == existingCollider, Is.True);
            Assert.That(existingCollider.IsCreated, Is.True);
        }

        private void AssertCreateClusterRollbackOnFault(ClusterCreationFaultPoint targetFaultPoint)
        {
            var em = _testWorld.EntityManager;
            var existingPosition = new float3(5f, 1f, -2f);
            var existingVelocity = new float3(1f, 0f, 0f);
            var existingEntity = _testWorld.CreateDynamicProjectileBox(
                position: existingPosition,
                halfExtents: new float3(0.4f),
                mass: 2f,
                linearVelocity: existingVelocity,
                gravityFactor: 0f
            );
            var existingCollider = em.GetComponentData<PhysicsCollider>(existingEntity).Value;

            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var borrowedCollider = _testWorld.TrackBlob(
                DestructibleGraphBuilder.CreateChunkBoxCollider(new float3(0.45f), CollisionFilter.Default, material)
            );
            Assert.That(borrowedCollider.IsCreated, Is.True);

            var baselineEntityCount = em.UniversalQuery.CalculateEntityCount();
            var expectedMessage = "Injected fault at " + targetFaultPoint;
            var chunkFaultTriggerCount = 0;

            var inputs = new NativeArray<ChunkBuildInput>(3, Allocator.Temp);
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                    IsAnchor = true,
                    CustomCollider = borrowedCollider,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(1f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };
                inputs[2] = new ChunkBuildInput
                {
                    LocalPosition = new float3(2f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };

                var thrown = Assert.Throws<InvalidOperationException>(() =>
                    DestructionFactory.CreateCluster(
                        em,
                        inputs,
                        ClusterCreationSettings.Default,
                        faultInjector: point =>
                        {
                            if (point != targetFaultPoint)
                            {
                                return;
                            }

                            if (point == ClusterCreationFaultPoint.AfterChunkEntityCreated)
                            {
                                chunkFaultTriggerCount++;
                                if (chunkFaultTriggerCount < 2)
                                {
                                    return;
                                }
                            }

                            throw new InvalidOperationException(expectedMessage);
                        }
                    )
                );

                Assert.That(thrown.Message, Is.EqualTo(expectedMessage));
            }
            finally
            {
                inputs.Dispose();
            }

            Assert.That(em.UniversalQuery.CalculateEntityCount(), Is.EqualTo(baselineEntityCount));

            using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
            using var chunkQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ChunkTag>());
            Assert.That(clusterQuery.CalculateEntityCount(), Is.EqualTo(0));
            Assert.That(chunkQuery.CalculateEntityCount(), Is.EqualTo(0));

            Assert.That(borrowedCollider.IsCreated, Is.True);
            unsafe
            {
                Assert.That(borrowedCollider.Value.Type, Is.EqualTo(ColliderType.Box));
            }

            Assert.That(em.Exists(existingEntity), Is.True);
            Assert.That(em.GetComponentData<LocalTransform>(existingEntity).Position, Is.EqualTo(existingPosition));
            Assert.That(em.GetComponentData<PhysicsVelocity>(existingEntity).Linear, Is.EqualTo(existingVelocity));
            Assert.That(em.GetComponentData<PhysicsCollider>(existingEntity).Value == existingCollider, Is.True);
            Assert.That(existingCollider.IsCreated, Is.True);
        }

        [Test]
        public void DestructionFactory_SingleOwnershipAndDeferredReclamation_BalancesOwnedBlobsWithoutPrematureFree()
        {
            DestructionFactory.ReclaimPendingBlobs();
            var baselinePendingRecords = DestructionFactory.PendingReclamationCount;
            var baselinePendingBlobs = DestructionFactory.PendingBlobCount;

            var em = _testWorld.EntityManager;
            var inputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(-0.5f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0.5f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };

                var handle = DestructionFactory.CreateCluster(em, inputs, ClusterCreationSettings.Default);
                Assert.That(handle.OwnedColliderCount, Is.GreaterThan(0));
                Assert.That(handle.IsDisposed, Is.False);
                Assert.That(handle.IsPendingReclamation, Is.False);

                // Disposing the handle while entities still reference owned blobs must defer reclamation rather than freeing early.
                Assert.That(handle.TryDispose(), Is.False);
                handle.Dispose();
                Assert.That(handle.IsDisposed, Is.False);
                Assert.That(handle.IsPendingReclamation, Is.True);
                Assert.That(DestructionFactory.PendingReclamationCount, Is.EqualTo(baselinePendingRecords + 1));
                Assert.That(DestructionFactory.PendingBlobCount, Is.GreaterThan(baselinePendingBlobs));

                Assert.That(handle.DestroyEntitiesAndDispose(), Is.True);
                Assert.That(handle.IsDisposed, Is.True);
                Assert.That(handle.IsPendingReclamation, Is.False);
                Assert.That(DestructionFactory.PendingReclamationCount, Is.EqualTo(baselinePendingRecords));
                Assert.That(DestructionFactory.PendingBlobCount, Is.EqualTo(baselinePendingBlobs));
            }
            finally
            {
                inputs.Dispose();
            }
        }

        [Test]
        public void DestructionFactory_CreationFaultAfterPhysicsColliderAdded_LeavesZeroPendingBlobLeaks()
        {
            DestructionFactory.ReclaimPendingBlobs();
            var baselinePendingRecords = DestructionFactory.PendingReclamationCount;
            var baselinePendingBlobs = DestructionFactory.PendingBlobCount;

            var em = _testWorld.EntityManager;
            var inputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(-0.5f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0.5f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };

                Assert.Throws<InvalidOperationException>(() =>
                    DestructionFactory.CreateCluster(
                        em,
                        inputs,
                        ClusterCreationSettings.Default,
                        faultInjector: point =>
                        {
                            if (point == ClusterCreationFaultPoint.AfterPhysicsColliderAdded)
                            {
                                throw new InvalidOperationException("Simulated secondary creation failure.");
                            }
                        }
                    )
                );

                Assert.That(DestructionFactory.PendingReclamationCount, Is.EqualTo(baselinePendingRecords));
                Assert.That(DestructionFactory.PendingBlobCount, Is.EqualTo(baselinePendingBlobs));
            }
            finally
            {
                inputs.Dispose();
            }
        }

        private static Entity FindSingleSubCluster(EntityManager em, Entity parentClusterEntity)
        {
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            var found = Entity.Null;
            for (var i = 0; i < entities.Length; i++)
            {
                if (entities[i] == parentClusterEntity)
                {
                    continue;
                }

                Assert.That(found, Is.EqualTo(Entity.Null), "Expected exactly one sub-cluster entity.");
                found = entities[i];
            }

            return found;
        }

        private void SpawnSphereField(
            float3 center,
            float radius,
            float strainAmount,
            float impulseStrength = 0f,
            float falloffExponent = 1f
        )
        {
            SpawnSphereField(_testWorld.EntityManager, center, radius, strainAmount, impulseStrength, falloffExponent);
        }

        private static void SpawnSphereField(
            EntityManager em,
            float3 center,
            float radius,
            float strainAmount,
            float impulseStrength = 0f,
            float falloffExponent = 1f
        )
        {
            var entity = em.CreateEntity();
            em.AddComponentData(
                entity,
                DestructionFieldRequest.CreateSphere(center, radius, strainAmount, impulseStrength, falloffExponent)
            );
        }

        private Entity CreateDebrisEntity(
            DebrisRestBehavior restBehavior,
            float maxLifetime,
            float sleepSpeedThreshold,
            float sleepAngularThreshold,
            float sleepDuration,
            float3 linearVelocity
        )
        {
            var em = _testWorld.EntityManager;
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var collider = _testWorld.TrackBlob(
                DestructibleGraphBuilder.CreateChunkBoxCollider(new float3(0.5f), CollisionFilter.Default, material)
            );

            var entity = em.CreateEntity();
            em.AddComponentData(entity, LocalTransform.FromPosition(float3.zero));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.identity });
            em.AddComponentData(entity, new PhysicsCollider { Value = collider });

            unsafe
            {
                em.AddComponentData(entity, PhysicsMass.CreateDynamic(collider.Value.MassProperties, 1f));
            }

            em.AddComponentData(entity, new PhysicsVelocity { Linear = linearVelocity, Angular = float3.zero });
            em.AddComponentData(
                entity,
                new DebrisLifetime
                {
                    ElapsedTime = 0f,
                    MaxLifetime = maxLifetime,
                    LowSpeedElapsed = 0f,
                    SleepSpeedThreshold = sleepSpeedThreshold,
                    SleepAngularSpeedThreshold = sleepAngularThreshold,
                    SleepDuration = sleepDuration,
                    RestBehavior = restBehavior,
                    IsSettled = 0,
                }
            );
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            return entity;
        }
    }
}
