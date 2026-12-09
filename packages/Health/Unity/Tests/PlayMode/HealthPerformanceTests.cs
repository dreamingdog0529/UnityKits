using System;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthPerformanceTests
    {
        private static World CreatePerfWorld(string name, out HealthSystemGroup healthGroup)
        {
            var world = new World(name);
            var simGroup = world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            healthGroup = world.GetOrCreateSystemManaged<HealthSystemGroup>();

            simGroup.AddSystemToUpdateList(healthGroup);
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthEventClearSystem>());
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthTimerSystem>());
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthLifecyclePreSystem>());
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthDamageSystem>());
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthHealSystem>());
            healthGroup.AddSystemToUpdateList(world.GetOrCreateSystem<HealthKillSystem>());

            healthGroup.SortSystems();
            simGroup.SortSystems();
            return world;
        }

        [Test]
        public void SteadyState_TenThousandEntities_ZeroGcAllocations()
        {
            const int entityCount = 10000;
            const int warmupSteps = 5;
            const int measuredSteps = 20;
            const float dt = 1f / 60f;

            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;

            try
            {
                using var world = CreatePerfWorld("HealthPerfWorld_10k", out var healthGroup);
                var em = world.EntityManager;
                var entities = new NativeArray<Entity>(entityCount, Allocator.Temp);

                try
                {
                    var spec = HealthSpec.Create(1000f, maxShield: 100f, initialShield: 50f);
                    for (var i = 0; i < entityCount; i++)
                    {
                        var entity = HealthFactory.Create(em, in spec);
                        entities[i] = entity;

                        var mods = em.GetBuffer<HealthModifier>(entity);
                        HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.Multiply, 0.8f);
                        HealthCommands.AddModifier(mods, HealthModifierTarget.Heal, HealthModifierOp.FlatAdd, 2f);
                    }

                    // 事前にイベントバッファ容量を拡張してウォームアップ中のネイティブ再確保を済ませる
                    var singleton = HealthFactory.EnsureEventSingleton(em);
                    em.GetBuffer<HealthDamagedEvent>(singleton).EnsureCapacity(entityCount);
                    em.GetBuffer<HealthHealedEvent>(singleton).EnsureCapacity(entityCount);

                    double elapsed = 0.0;
                    for (var step = 0; step < warmupSteps; step++)
                    {
                        EnqueueBatchRequests(em, entities);
                        elapsed += dt;
                        world.SetTime(new TimeData(elapsed, dt));
                        healthGroup.Update();
                        em.CompleteAllTrackedJobs();
                    }

                    long totalTicks = 0;
                    long totalAllocatedBytes = 0;

                    for (var step = 0; step < measuredSteps; step++)
                    {
                        EnqueueBatchRequests(em, entities);
                        elapsed += dt;
                        world.SetTime(new TimeData(elapsed, dt));

                        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                        var startTick = Stopwatch.GetTimestamp();

                        healthGroup.Update();
                        em.CompleteAllTrackedJobs();

                        var endTick = Stopwatch.GetTimestamp();
                        var allocAfter = GC.GetAllocatedBytesForCurrentThread();

                        totalTicks += endTick - startTick;
                        totalAllocatedBytes += allocAfter - allocBefore;
                    }

                    var avgMs = totalTicks * 1000.0 / Stopwatch.Frequency / measuredSteps;

                    TestContext.WriteLine(
                        $"{entityCount} health entities steady-state: avg={avgMs:F3} ms/step, GC alloc={totalAllocatedBytes} bytes over {measuredSteps} steps"
                    );

                    Assert.That(totalAllocatedBytes, Is.EqualTo(0L));
                    Assert.That(avgMs, Is.LessThan(50.0), "1 ステップあたりの平均処理時間が上限を超過しています");
                }
                finally
                {
                    entities.Dispose();
                }
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
            }
        }

        private static void EnqueueBatchRequests(EntityManager em, NativeArray<Entity> entities)
        {
            for (var i = 0; i < entities.Length; i++)
            {
                var entity = entities[i];
                HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(entity), 5f);
                HealthCommands.EnqueueHeal(em.GetBuffer<HealRequest>(entity), 4f);
            }
        }
    }
}
