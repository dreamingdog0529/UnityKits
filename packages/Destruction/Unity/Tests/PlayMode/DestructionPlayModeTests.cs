using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Destruction.Tests.PlayMode
{
    [TestFixture]
    public sealed class DestructionPlayModeTests
    {
        private const float FixedDt = 1f / 60f;
        private const float FloorY = 0f;
        private const float FloorHalfExtentXZ = 50f;
        private const float FloorHalfExtentY = 0.5f;
        private const float ChunkHalfExtent = 0.5f;
        private const float SubClusterChunkMass = 2f;
        private const float SubClusterStrainThreshold = 5f;
        private const float SubClusterCollisionDamageScale = 2f;
        private const float SubClusterMinimumCollisionImpulse = 0.5f;
        private const float CutFieldRadius = 0.4f;
        private const float CutFieldStrain = 50f;
        private const int ExpectedSubClusterChunkCount = 3;
        private const int MidAirCheckSteps = 15;
        private const int MaxFloorImpactSteps = 160;
        private const int ConvexVertexCount = 8;
        private const int ConvexTowerChunkCount = 3;
        private const float ProjectileStartX = -2f;
        private const float ProjectileHalfExtent = 0.4f;
        private const float ProjectileMass = 10f;
        private const float ProjectileSpeed = 25f;
        private const int ProjectileImpactSteps = 15;
        private const int ExpectedSharedGridOwnedColliders = 2;
        private const int GridDimension = 3;
        private const float SequentialFieldRadius = 0.8f;
        private const float SequentialFieldStrain = 50f;
        private const float SequentialFieldImpulse = 3f;
        private const float ShortDebrisMaxLifetime = 0.25f;
        private const float ShortDebrisSleepDuration = 0.1f;
        private const int CleanupFlushSteps = 25;
        private const float DemoFixedDt = 0.02f;
        private const float DemoFloorHalfExtentXZ = 30f;
        private const float DemoChunkSize = 0.8f;
        private const int DemoGridSize = 5;
        private const float DemoBlastRadius = 2.92f;
        private const float DemoBlastStrain = 25f;
        private const float DemoBlastImpulse = 8f;
        private const float DemoCollisionDamageScale = 1.5f;
        private const float DemoMinimumCollisionImpulse = 0.25f;
        private const int DemoSimulationSteps = 120;
        private const float MaxAllowedLinearSpeed = 12f;
        private const float MaxAllowedDetachmentSpeedJump = 0.5f;

        private DestructionPlayModeTestWorld _testWorld;

        [SetUp]
        public void SetUp()
        {
            _testWorld = new DestructionPlayModeTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            _testWorld?.Dispose();
            _testWorld = null;
        }

        [Test]
        public void PartialClusterDetachment_FallsAsSubClusterAndShattersOnFloorImpact()
        {
            _testWorld.CreateStaticFloor(FloorY, new float3(FloorHalfExtentXZ, FloorHalfExtentY, FloorHalfExtentXZ));

            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = true;
            settings.DefaultConnectionStrength = SubClusterStrainThreshold;
            settings.CollisionDamageScale = SubClusterCollisionDamageScale;
            settings.MinimumCollisionImpulse = SubClusterMinimumCollisionImpulse;

            var em = _testWorld.EntityManager;
            var inputs = new NativeArray<ChunkBuildInput>(5, Allocator.Temp);
            RuntimeClusterHandle handle;
            try
            {
                var halfExtents = new float3(ChunkHalfExtent);
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0f, 8f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = SubClusterChunkMass,
                    StrainThreshold = SubClusterStrainThreshold,
                    IsAnchor = true,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(1f, 8f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = SubClusterChunkMass,
                    StrainThreshold = SubClusterStrainThreshold,
                    IsAnchor = false,
                };
                inputs[2] = new ChunkBuildInput
                {
                    LocalPosition = new float3(2f, 8f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = SubClusterChunkMass,
                    StrainThreshold = SubClusterStrainThreshold,
                    IsAnchor = false,
                };
                inputs[3] = new ChunkBuildInput
                {
                    LocalPosition = new float3(3f, 8f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = SubClusterChunkMass,
                    StrainThreshold = SubClusterStrainThreshold,
                    IsAnchor = false,
                };
                inputs[4] = new ChunkBuildInput
                {
                    LocalPosition = new float3(4f, 8f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = halfExtents,
                    Mass = SubClusterChunkMass,
                    StrainThreshold = SubClusterStrainThreshold,
                    IsAnchor = false,
                };

                handle = _testWorld.Track(DestructionFactory.CreateCluster(em, inputs, settings));
            }
            finally
            {
                inputs.Dispose();
            }

            _testWorld.SpawnSphereField(new float3(1f, 8f, 0f), CutFieldRadius, CutFieldStrain);
            _testWorld.StepWithPhysics(FixedDt);

            var parentChunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(parentChunks[0].State, Is.EqualTo(ChunkState.Attached));
            for (var i = 1; i < parentChunks.Length; i++)
            {
                Assert.That(parentChunks[i].State, Is.EqualTo(ChunkState.Detached));
            }

            var subClusterEntity = FindSubClusterEntity(em, handle.ClusterEntity);
            Assert.That(subClusterEntity, Is.Not.EqualTo(Entity.Null));

            var subCluster = em.GetComponentData<DestructibleCluster>(subClusterEntity);
            Assert.That(subCluster.IgnoreAnchors, Is.EqualTo((byte)1));
            Assert.That(subCluster.IsStaticCluster, Is.EqualTo((byte)0));
            Assert.That(em.HasComponent<PhysicsVelocity>(subClusterEntity), Is.True);

            var initialSubClusterY = em.GetComponentData<LocalTransform>(subClusterEntity).Position.y;
            var initialSubClusterAttached = CountAttachedChunks(em, subClusterEntity);
            Assert.That(initialSubClusterAttached, Is.EqualTo(ExpectedSubClusterChunkCount));

            for (var i = 0; i < MidAirCheckSteps; i++)
            {
                _testWorld.StepWithPhysics(FixedDt);
            }

            var midAirTransform = em.GetComponentData<LocalTransform>(subClusterEntity);
            var midAirVelocity = em.GetComponentData<PhysicsVelocity>(subClusterEntity);
            Assert.That(midAirTransform.Position.y, Is.LessThan(initialSubClusterY));
            Assert.That(midAirVelocity.Linear.y, Is.LessThan(0f));
            Assert.That(CountAttachedChunks(em, subClusterEntity), Is.EqualTo(ExpectedSubClusterChunkCount));

            var secondaryDetachmentOccurred = false;
            for (var i = 0; i < MaxFloorImpactSteps; i++)
            {
                _testWorld.StepWithPhysics(FixedDt);
                if (!em.Exists(subClusterEntity))
                {
                    secondaryDetachmentOccurred = true;
                    break;
                }

                if (CountAttachedChunks(em, subClusterEntity) < ExpectedSubClusterChunkCount)
                {
                    secondaryDetachmentOccurred = true;
                    break;
                }
            }

            Assert.That(
                secondaryDetachmentOccurred,
                Is.True,
                "Sub-cluster must undergo secondary detachment upon impacting the static floor."
            );
        }

        [Test]
        public void ConvexColliderCluster_DetachesOnCollisionAndDisposesCleanly()
        {
            using var isolatedWorld = new DestructionPlayModeTestWorld("ConvexColliderPlayModeWorld");
            var em = isolatedWorld.EntityManager;

            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = true;
            settings.CollisionDamageScale = 1f;
            settings.MinimumCollisionImpulse = SubClusterMinimumCollisionImpulse;

            var vertices = new NativeArray<float3>(ConvexVertexCount, Allocator.Temp);
            var inputs = new NativeArray<ChunkBuildInput>(ConvexTowerChunkCount, Allocator.Temp);
            RuntimeClusterHandle handle;
            BlobAssetReference<Collider> convexCollider;
            try
            {
                FillUnitCubeVertices(vertices, ChunkHalfExtent);
                var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
                convexCollider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                    vertices,
                    CollisionFilter.Default,
                    material
                );
                Assert.That(convexCollider.IsCreated, Is.True);

                var halfExtents = new float3(ChunkHalfExtent);
                for (var i = 0; i < ConvexTowerChunkCount; i++)
                {
                    inputs[i] = new ChunkBuildInput
                    {
                        LocalPosition = new float3(0f, i, 0f),
                        LocalRotation = quaternion.identity,
                        HalfExtents = halfExtents,
                        Mass = 1f,
                        StrainThreshold = SubClusterStrainThreshold,
                        IsAnchor = i == 0,
                        CustomCollider = convexCollider,
                    };
                }

                handle = isolatedWorld.Track(DestructionFactory.CreateCluster(em, inputs, settings));
                Assert.That(handle.OwnedColliderCount, Is.EqualTo(1));
                isolatedWorld.TrackBlob(convexCollider);
            }
            finally
            {
                inputs.Dispose();
                vertices.Dispose();
            }

            isolatedWorld.CreateDynamicProjectileBox(
                position: new float3(ProjectileStartX, 2f, 0f),
                halfExtents: new float3(ProjectileHalfExtent),
                mass: ProjectileMass,
                linearVelocity: new float3(ProjectileSpeed, 0f, 0f),
                gravityFactor: 0f
            );

            for (var i = 0; i < ProjectileImpactSteps; i++)
            {
                isolatedWorld.StepWithPhysics(FixedDt);
            }

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            Assert.That(chunks[2].AccumulatedStrain, Is.GreaterThan(0f));
            Assert.That(chunks[2].State, Is.EqualTo(ChunkState.Detached));
            Assert.That(chunks[0].State, Is.EqualTo(ChunkState.Attached));

            Assert.DoesNotThrow(() => isolatedWorld.Dispose());
        }

        [Test]
        public void SharedGridCollider_SequentialDestructionAndCleanup_CompletesWithoutErrors()
        {
            using var isolatedWorld = new DestructionPlayModeTestWorld("SharedGridSequentialWorld");
            var em = isolatedWorld.EntityManager;

            isolatedWorld.CreateStaticFloor(-2f, new float3(FloorHalfExtentXZ, FloorHalfExtentY, FloorHalfExtentXZ));

            var settings = ClusterCreationSettings.Default;
            settings.IsStaticCluster = true;
            settings.DebrisRestBehavior = DebrisRestBehavior.Destroy;
            settings.DebrisMaxLifetime = ShortDebrisMaxLifetime;
            settings.DebrisSleepDuration = ShortDebrisSleepDuration;

            var handle = isolatedWorld.Track(
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(GridDimension, GridDimension, GridDimension),
                    new float3(1f),
                    settings,
                    anchorBottomLayer: true,
                    chunkMass: 1f,
                    strainThreshold: DestructionConstants.DefaultStrainThreshold
                )
            );

            Assert.That(handle.OwnedColliderCount, Is.EqualTo(ExpectedSharedGridOwnedColliders));

            isolatedWorld.SpawnSphereField(
                new float3(1f, 1f, 0f),
                SequentialFieldRadius,
                SequentialFieldStrain,
                SequentialFieldImpulse
            );
            isolatedWorld.StepWithPhysics(FixedDt);
            isolatedWorld.StepWithPhysics(FixedDt);

            isolatedWorld.SpawnSphereField(
                new float3(-1f, 1f, 0f),
                SequentialFieldRadius,
                SequentialFieldStrain,
                SequentialFieldImpulse
            );
            isolatedWorld.StepWithPhysics(FixedDt);
            isolatedWorld.StepWithPhysics(FixedDt);

            isolatedWorld.SpawnSphereField(
                new float3(0f, 0f, 1f),
                SequentialFieldRadius,
                SequentialFieldStrain,
                SequentialFieldImpulse
            );
            for (var i = 0; i < CleanupFlushSteps; i++)
            {
                isolatedWorld.StepWithPhysics(FixedDt);
            }

            var chunks = em.GetBuffer<ClusterChunkElement>(handle.ClusterEntity);
            var detachedCount = 0;
            for (var i = 0; i < chunks.Length; i++)
            {
                if (chunks[i].State == ChunkState.Detached)
                {
                    detachedCount++;
                }
            }

            Assert.That(detachedCount, Is.GreaterThan(0));
            Assert.DoesNotThrow(() => isolatedWorld.Dispose());
        }

        [Test]
        public void OwnerRetainsHandleThroughFieldStep()
        {
            var isolatedWorld = new DestructionPlayModeTestWorld("OwnerRetainsHandleWorld");
            RuntimeClusterHandle ownedHandle = null;
            try
            {
                isolatedWorld.CreateStaticFloor(
                    -2f,
                    new float3(FloorHalfExtentXZ, FloorHalfExtentY, FloorHalfExtentXZ)
                );

                // 初期化関数を抜けても所有者がハンドルを保持し続ける構成を検証する
                ownedHandle = CreateGridAndEnqueueField(isolatedWorld);

                var em = isolatedWorld.EntityManager;
                Assert.That(ownedHandle, Is.Not.Null);
                Assert.That(em.Exists(ownedHandle.ClusterEntity), Is.True);
                Assert.That(
                    em.GetComponentData<DestructibleCluster>(ownedHandle.ClusterEntity).Graph.IsCreated,
                    Is.True
                );
                Assert.That(ownedHandle.OwnedColliderCount, Is.EqualTo(ExpectedSharedGridOwnedColliders));

                // 初期化関数復帰後の後続ステップで破壊力場が消費され分離が進むこと
                isolatedWorld.StepWithPhysics(FixedDt);
                isolatedWorld.StepWithPhysics(FixedDt);

                using (var fieldQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructionFieldRequest>()))
                {
                    Assert.That(fieldQuery.CalculateEntityCount(), Is.EqualTo(0));
                }

                var chunks = em.GetBuffer<ClusterChunkElement>(ownedHandle.ClusterEntity);
                var detachedCount = 0;
                for (var i = 0; i < chunks.Length; i++)
                {
                    if (chunks[i].State == ChunkState.Detached)
                    {
                        detachedCount++;
                    }
                }

                Assert.That(detachedCount, Is.GreaterThan(0));

                // 1. Job 完了 -> 2. World 破棄 -> 3. ハンドル解放の順で安全に解放できること
                em.CompleteAllTrackedJobs();
                isolatedWorld.Dispose();
                Assert.DoesNotThrow(() => ownedHandle.Dispose());
                Assert.DoesNotThrow(() => ownedHandle.Dispose());
                Assert.That(ownedHandle.OwnedColliderCount, Is.EqualTo(0));
                ownedHandle = null;
            }
            finally
            {
                isolatedWorld.Dispose();
                ownedHandle?.Dispose();
            }
        }

        private static RuntimeClusterHandle CreateGridAndEnqueueField(DestructionPlayModeTestWorld testWorld)
        {
            var settings = ClusterCreationSettings.Default;
            settings.WorldPosition = new float3(0f, 1.5f, 0f);
            settings.IsStaticCluster = true;
            settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

            var handle = DestructionFactory.CreateGridCluster(
                testWorld.EntityManager,
                new int3(GridDimension, GridDimension, GridDimension),
                new float3(1f),
                settings,
                anchorBottomLayer: true
            );

            testWorld.SpawnSphereField(new float3(0f, 1.5f, 0f), 1.8f, 25f, 8f, 1f);

            return handle;
        }

        [Test]
        public void Demo5x5x5CenterBlast_Radius292_SubClusterBreakHasNoAbnormalEjection()
        {
            using var isolatedWorld = new DestructionPlayModeTestWorld("Demo5x5x5ReproWorld");
            var em = isolatedWorld.EntityManager;

            isolatedWorld.CreateStaticFloor(
                FloorY,
                new float3(DemoFloorHalfExtentXZ, FloorHalfExtentY, DemoFloorHalfExtentXZ)
            );

            var halfHeight = DemoGridSize * DemoChunkSize * 0.5f;
            var center = new float3(0f, halfHeight, 0f);

            var settings = ClusterCreationSettings.Default;
            settings.WorldPosition = center;
            settings.IsStaticCluster = true;
            settings.CollisionDamageScale = DemoCollisionDamageScale;
            settings.MinimumCollisionImpulse = DemoMinimumCollisionImpulse;
            settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

            isolatedWorld.Track(
                DestructionFactory.CreateGridCluster(
                    em,
                    new int3(DemoGridSize, DemoGridSize, DemoGridSize),
                    new float3(DemoChunkSize),
                    settings,
                    anchorBottomLayer: true
                )
            );

            isolatedWorld.SpawnSphereField(center, DemoBlastRadius, DemoBlastStrain, DemoBlastImpulse);

            using var velocityQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PhysicsVelocity>());
            using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());

            var physicsGroup = isolatedWorld.World.GetExistingSystemManaged<Unity.Physics.Systems.PhysicsSystemGroup>();
            var afterPhysicsGroup =
                isolatedWorld.World.GetExistingSystemManaged<Unity.Physics.Systems.AfterPhysicsSystemGroup>();
            var endFixedEcb =
                isolatedWorld.World.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

            var elapsed = 0.0;
            var peakSubClusterCount = 0;
            var subClusterBroken = false;
            var maxLinearSpeed = 0f;
            var maxDetachmentSpeedJump = 0f;
            var maxDetachmentUpwardJump = 0f;
            var maxPostBreakSolverSpeedJump = 0f;
            var detachedPreviousStep = false;

            const int initialVelocityMapCapacity = 256;
            var prevVelocities = new NativeHashMap<Entity, float3>(initialVelocityMapCapacity, Allocator.Temp);
            try
            {
                for (var step = 0; step < DemoSimulationSteps; step++)
                {
                    elapsed += DemoFixedDt;
                    isolatedWorld.World.SetTime(new Unity.Core.TimeData(elapsed, DemoFixedDt));

                    physicsGroup.Update();
                    em.CompleteAllTrackedJobs();

                    var postPhysMax = MeasureMaxLinearSpeed(velocityQuery);
                    var postPhysMaxUp = MeasureMaxUpwardSpeed(velocityQuery);

                    if (detachedPreviousStep)
                    {
                        using var entities = velocityQuery.ToEntityArray(Allocator.Temp);
                        using var velocities = velocityQuery.ToComponentDataArray<PhysicsVelocity>(Allocator.Temp);
                        for (var i = 0; i < entities.Length; i++)
                        {
                            if (prevVelocities.TryGetValue(entities[i], out var prevVel))
                            {
                                var solverJump = math.length(velocities[i].Linear) - math.length(prevVel);
                                if (solverJump > maxPostBreakSolverSpeedJump)
                                {
                                    maxPostBreakSolverSpeedJump = solverJump;
                                }
                            }
                        }
                    }

                    var preDestBodyCount = velocityQuery.CalculateEntityCount();

                    afterPhysicsGroup.Update();
                    endFixedEcb.Update();
                    em.CompleteAllTrackedJobs();

                    var postDestBodyCount = velocityQuery.CalculateEntityCount();
                    detachedPreviousStep = step > 0 && postDestBodyCount > preDestBodyCount;

                    var postDestMax = MeasureMaxLinearSpeed(velocityQuery);
                    if (postDestMax > maxLinearSpeed)
                    {
                        maxLinearSpeed = postDestMax;
                    }

                    if (step > 0)
                    {
                        var speedJump = postDestMax - postPhysMax;
                        if (speedJump > maxDetachmentSpeedJump)
                        {
                            maxDetachmentSpeedJump = speedJump;
                        }

                        var upwardJump = MeasureMaxUpwardSpeed(velocityQuery) - postPhysMaxUp;
                        if (upwardJump > maxDetachmentUpwardJump)
                        {
                            maxDetachmentUpwardJump = upwardJump;
                        }
                    }

                    prevVelocities.Clear();
                    using (var entities = velocityQuery.ToEntityArray(Allocator.Temp))
                    using (var velocities = velocityQuery.ToComponentDataArray<PhysicsVelocity>(Allocator.Temp))
                    {
                        for (var i = 0; i < entities.Length; i++)
                        {
                            prevVelocities[entities[i]] = velocities[i].Linear;
                        }
                    }

                    var subClusterCount = CountSubClusters(clusterQuery);
                    if (subClusterCount > peakSubClusterCount)
                    {
                        peakSubClusterCount = subClusterCount;
                    }
                    else if (peakSubClusterCount > 0 && subClusterCount < peakSubClusterCount)
                    {
                        subClusterBroken = true;
                    }
                }
            }
            finally
            {
                prevVelocities.Dispose();
            }

            Assert.That(
                peakSubClusterCount,
                Is.GreaterThan(0),
                "Expected dynamic sub-clusters from 5x5x5 center blast."
            );
            Assert.That(subClusterBroken, Is.True, "Expected dynamic sub-clusters to break during simulation.");
            Assert.That(maxLinearSpeed, Is.LessThan(MaxAllowedLinearSpeed));
            Assert.That(maxDetachmentSpeedJump, Is.LessThan(MaxAllowedDetachmentSpeedJump));
            Assert.That(maxDetachmentUpwardJump, Is.LessThan(MaxAllowedDetachmentSpeedJump));
            Assert.That(maxPostBreakSolverSpeedJump, Is.LessThan(MaxAllowedLinearSpeed * 0.5f));
        }

        private static float MeasureMaxLinearSpeed(EntityQuery velocityQuery)
        {
            using var velocities = velocityQuery.ToComponentDataArray<PhysicsVelocity>(Allocator.Temp);
            var maxSpeed = 0f;
            for (var i = 0; i < velocities.Length; i++)
            {
                var speed = math.length(velocities[i].Linear);
                if (speed > maxSpeed)
                {
                    maxSpeed = speed;
                }
            }

            return maxSpeed;
        }

        private static float MeasureMaxUpwardSpeed(EntityQuery velocityQuery)
        {
            using var velocities = velocityQuery.ToComponentDataArray<PhysicsVelocity>(Allocator.Temp);
            var maxUp = 0f;
            for (var i = 0; i < velocities.Length; i++)
            {
                if (velocities[i].Linear.y > maxUp)
                {
                    maxUp = velocities[i].Linear.y;
                }
            }

            return maxUp;
        }

        private static int CountSubClusters(EntityQuery clusterQuery)
        {
            using var clusters = clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
            var count = 0;
            for (var i = 0; i < clusters.Length; i++)
            {
                if (clusters[i].IgnoreAnchors != 0)
                {
                    count++;
                }
            }

            return count;
        }

        private static Entity FindSubClusterEntity(EntityManager em, Entity parentClusterEntity)
        {
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < entities.Length; i++)
            {
                if (entities[i] != parentClusterEntity)
                {
                    return entities[i];
                }
            }

            return Entity.Null;
        }

        private static int CountAttachedChunks(EntityManager em, Entity clusterEntity)
        {
            var chunks = em.GetBuffer<ClusterChunkElement>(clusterEntity);
            var attached = 0;
            for (var i = 0; i < chunks.Length; i++)
            {
                if (chunks[i].State == ChunkState.Attached)
                {
                    attached++;
                }
            }

            return attached;
        }

        private static void FillUnitCubeVertices(NativeArray<float3> vertices, float halfExtent)
        {
            var index = 0;
            for (var sx = -1; sx <= 1; sx += 2)
            {
                for (var sy = -1; sy <= 1; sy += 2)
                {
                    for (var sz = -1; sz <= 1; sz += 2)
                    {
                        vertices[index++] = new float3(sx * halfExtent, sy * halfExtent, sz * halfExtent);
                    }
                }
            }
        }
    }
}
