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
