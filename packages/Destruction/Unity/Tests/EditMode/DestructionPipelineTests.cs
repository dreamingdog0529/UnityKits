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
