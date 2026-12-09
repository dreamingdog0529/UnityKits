using System;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;

namespace UnityKits.Projectiles.Tests
{
    [TestFixture]
    public sealed class ProjectilePerformanceTests
    {
        [TestCase(1000)]
        [TestCase(5000)]
        public void SteadyState_MultipleProjectiles_ZeroGcAllocations(int projectileCount)
        {
            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            var wallBlob = BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = new float3(200f, 200f, 1f),
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                Material.Default
            );

            try
            {
                using var world = CreatePerfWorld($"ProjectilePerfWorld_{projectileCount}");
                var em = world.EntityManager;
                var projectileGroup = world.GetExistingSystemManaged<ProjectileSystemGroup>();
                var endFixedEcb = world.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

                var wall = em.CreateEntity();
                var wallPos = new float3(0f, 0f, 5000f);
                em.AddComponentData(wall, LocalTransform.FromPosition(wallPos));
                em.AddComponentData(wall, new LocalToWorld { Value = float4x4.Translate(wallPos) });
                em.AddComponentData(wall, new PhysicsCollider { Value = wallBlob });
                em.AddSharedComponent(wall, new PhysicsWorldIndex());

                world.GetExistingSystem<BuildPhysicsWorld>().Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();

                for (var i = 0; i < projectileCount; i++)
                {
                    var x = (i % 100) * 0.5f - 25f;
                    var y = (i / 100) * 0.5f;
                    var desc = ProjectileDesc.Bullet(
                        position: new float3(x, y, 0f),
                        velocity: new float3(0f, 0f, 40f),
                        radius: (i & 1) == 0 ? 0f : 0.1f,
                        maxLifetime: 60f
                    );
                    ProjectileFactory.Create(em, in desc);
                }

                // ウォームアップ（Burst JIT / 内部バッファ確保）
                const float dt = 1f / 60f;
                double elapsed = 0.0;
                for (var i = 0; i < 5; i++)
                {
                    elapsed += dt;
                    world.SetTime(new TimeData(elapsed, dt));
                    projectileGroup.Update();
                    endFixedEcb.Update();
                    em.CompleteAllTrackedJobs();
                }

                // 定常ステップ計測（20 ステップ、ヒープ確保しない Stopwatch.GetTimestamp を使用）
                const int measuredSteps = 20;
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var startTick = Stopwatch.GetTimestamp();

                for (var i = 0; i < measuredSteps; i++)
                {
                    elapsed += dt;
                    world.SetTime(new TimeData(elapsed, dt));
                    projectileGroup.Update();
                    endFixedEcb.Update();
                    em.CompleteAllTrackedJobs();
                }

                var endTick = Stopwatch.GetTimestamp();
                var allocAfter = GC.GetAllocatedBytesForCurrentThread();
                var allocatedBytes = allocAfter - allocBefore;
                var elapsedMs = (endTick - startTick) * 1000.0 / Stopwatch.Frequency;
                var avgMs = elapsedMs / measuredSteps;

                TestContext.WriteLine(
                    $"{projectileCount} projectiles steady-state: avg={avgMs:F3} ms/step, GC alloc={allocatedBytes} bytes over {measuredSteps} steps"
                );

                Assert.That(allocatedBytes, Is.EqualTo(0L));
                Assert.That(avgMs, Is.LessThan(50.0), "1 ステップあたりの平均処理時間が上限を超過しています");
                em.CompleteAllTrackedJobs();
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
                // world.Dispose() 完了後に BlobAssetReference を破棄する
                if (wallBlob.IsCreated)
                {
                    wallBlob.Dispose();
                }
            }
        }

        [Test]
        public void SteadyState_WithImpactsAndCleanup_ZeroGcAllocations()
        {
            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            var wallBlob = BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = new float3(200f, 200f, 1f),
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                Material.Default
            );

            try
            {
                using var world = CreatePerfWorld("ProjectilePerfWorld_Impacts");
                var em = world.EntityManager;
                var projectileGroup = world.GetExistingSystemManaged<ProjectileSystemGroup>();
                var endFixedEcb = world.GetExistingSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

                var wall = em.CreateEntity();
                var wallPos = new float3(0f, 0f, 5f);
                em.AddComponentData(wall, LocalTransform.FromPosition(wallPos));
                em.AddComponentData(wall, new LocalToWorld { Value = float4x4.Translate(wallPos) });
                em.AddComponentData(wall, new PhysicsCollider { Value = wallBlob });
                em.AddSharedComponent(wall, new PhysicsWorldIndex());

                world.GetExistingSystem<BuildPhysicsWorld>().Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();

                // ウォームアップ（着弾・破棄・バッファ拡張を事前完了させる）
                const float dt = 1f / 60f;
                double elapsed = 0.0;
                for (var i = 0; i < 100; i++)
                {
                    var desc = ProjectileDesc.Bullet(
                        position: new float3((i % 20) * 0.5f - 5f, (i / 20) * 0.5f, 4.4f),
                        velocity: new float3(0f, 0f, 60f),
                        radius: 0.05f,
                        maxLifetime: 5f
                    );
                    ProjectileFactory.Create(em, in desc);
                }

                elapsed += dt;
                world.SetTime(new TimeData(elapsed, dt));
                projectileGroup.Update();
                endFixedEcb.Update();
                em.CompleteAllTrackedJobs();

                // 計測用: 10 ステップかけて順次壁へ着弾・破棄される 500 発を配置
                for (var i = 0; i < 500; i++)
                {
                    var wave = i % 10;
                    var startZ = 4.4f - wave * 1.0f;
                    var desc = ProjectileDesc.Bullet(
                        position: new float3((i % 25) * 0.5f - 6f, (i / 25) * 0.5f, startZ),
                        velocity: new float3(0f, 0f, 60f),
                        radius: (i & 1) == 0 ? 0f : 0.05f,
                        maxLifetime: 5f
                    );
                    ProjectileFactory.Create(em, in desc);
                }

                const int measuredSteps = 12;
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var startTick = Stopwatch.GetTimestamp();

                for (var i = 0; i < measuredSteps; i++)
                {
                    elapsed += dt;
                    world.SetTime(new TimeData(elapsed, dt));
                    projectileGroup.Update();
                    endFixedEcb.Update();
                    em.CompleteAllTrackedJobs();
                }

                var endTick = Stopwatch.GetTimestamp();
                var allocAfter = GC.GetAllocatedBytesForCurrentThread();
                var allocatedBytes = allocAfter - allocBefore;
                var avgMs = ((endTick - startTick) * 1000.0 / Stopwatch.Frequency) / measuredSteps;

                TestContext.WriteLine(
                    $"500 projectiles with impacts & ECB cleanup: avg={avgMs:F3} ms/step, GC alloc={allocatedBytes} bytes over {measuredSteps} steps"
                );

                using var remainingQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>());
                Assert.That(remainingQuery.CalculateEntityCount(), Is.EqualTo(0));
                Assert.That(allocatedBytes, Is.EqualTo(0L));
                Assert.That(avgMs, Is.LessThan(50.0));
                em.CompleteAllTrackedJobs();
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
                if (wallBlob.IsCreated)
                {
                    wallBlob.Dispose();
                }
            }
        }

        private static World CreatePerfWorld(string name)
        {
            var world = new World(name);
            var simGroup = world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            var fixedGroup = world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var physicsGroup = world.GetOrCreateSystemManaged<PhysicsSystemGroup>();
            var physicsInitGroup = world.GetOrCreateSystemManaged<PhysicsInitializeGroup>();
            var afterPhysicsGroup = world.GetOrCreateSystemManaged<AfterPhysicsSystemGroup>();
            var projectileGroup = world.GetOrCreateSystemManaged<ProjectileSystemGroup>();
            var consumptionGroup = world.GetOrCreateSystemManaged<ProjectileEventConsumptionSystemGroup>();
            var endFixedEcb = world.GetOrCreateSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

            simGroup.AddSystemToUpdateList(fixedGroup);
            fixedGroup.AddSystemToUpdateList(physicsGroup);
            fixedGroup.AddSystemToUpdateList(afterPhysicsGroup);
            fixedGroup.AddSystemToUpdateList(endFixedEcb);
            physicsGroup.AddSystemToUpdateList(physicsInitGroup);
            physicsInitGroup.AddSystemToUpdateList(world.GetOrCreateSystem<BuildPhysicsWorld>());

            afterPhysicsGroup.AddSystemToUpdateList(projectileGroup);
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileBeginStepSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileShapeAndHomingSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileStepAndSweepSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileBeamResolveSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileDetonationAndFlushSystem>());
            projectileGroup.AddSystemToUpdateList(consumptionGroup);
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileCleanupSystem>());
            projectileGroup.SortSystems();

            ProjectileFactory.EnsureSingleton(world.EntityManager);
            return world;
        }
    }
}
