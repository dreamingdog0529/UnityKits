#if UNITYKITS_HEALTH_R3
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using Unity.Core;
using Unity.Entities;

namespace UnityKits.Health.R3.Tests
{
    [TestFixture]
    public sealed class HealthR3AdapterTests
    {
        private static World CreateWorldWithBridge(out HealthSystemGroup healthGroup, out HealthR3BridgeSystem bridge)
        {
            var world = new World("HealthR3TestWorld");
            var simGroup = world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            healthGroup = world.GetOrCreateSystemManaged<HealthSystemGroup>();
            bridge = world.GetOrCreateSystemManaged<HealthR3BridgeSystem>();

            simGroup.AddSystemToUpdateList(healthGroup);
            simGroup.AddSystemToUpdateList(bridge);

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
        public void BridgeSystem_EmitsAllEventTypesAndSupportsForEntityFilter()
        {
            using var world = CreateWorldWithBridge(out var healthGroup, out var bridge);
            var em = world.EntityManager;

            var spec = HealthSpec.Create(100f);
            var targetA = HealthFactory.Create(em, in spec);
            var targetB = HealthFactory.Create(em, in spec);

            var damagedA = new List<HealthDamagedEvent>();
            var healedAll = new List<HealthHealedEvent>();
            var diedAll = new List<HealthDiedEvent>();
            var revivedAll = new List<HealthRevivedEvent>();
            var maxChangedAll = new List<HealthMaxChangedEvent>();

            using var d1 = bridge.Stream.OnDamaged.ForEntity(targetA).Subscribe(damagedA.Add);
            using var d2 = bridge.Stream.OnHealed.Subscribe(healedAll.Add);
            using var d3 = bridge.Stream.OnDied.Subscribe(diedAll.Add);
            using var d4 = bridge.Stream.OnRevived.Subscribe(revivedAll.Add);
            using var d5 = bridge.Stream.OnMaxChanged.Subscribe(maxChangedAll.Add);

            HealthCommands.EnqueueSetMaxHealth(em.GetBuffer<HealthLifecycleRequest>(targetA), 120f);
            HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(targetA), 30f);
            HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(targetB), 100f);
            HealthCommands.EnqueueHeal(em.GetBuffer<HealRequest>(targetA), 10f);

            world.SetTime(new TimeData(0.016, 0.016f));
            healthGroup.Update();
            bridge.Update();

            Assert.That(maxChangedAll.Count, Is.EqualTo(1));
            Assert.That(damagedA.Count, Is.EqualTo(1));
            Assert.That(healedAll.Count, Is.EqualTo(1));
            Assert.That(diedAll.Count, Is.EqualTo(1));
            Assert.That(diedAll[0].Target, Is.EqualTo(targetB));

            HealthCommands.EnqueueRevive(em.GetBuffer<HealthLifecycleRequest>(targetB), 50f);
            world.SetTime(new TimeData(0.032, 0.016f));
            healthGroup.Update();
            bridge.Update();

            Assert.That(revivedAll.Count, Is.EqualTo(1));
            Assert.That(revivedAll[0].Target, Is.EqualTo(targetB));
            Assert.That(revivedAll[0].RestoredHealth, Is.EqualTo(50f).Within(1e-5f));
        }

        [Test]
        public void BridgeSystem_AllowsReentrantDamageAndEntityDestructionInsideSubscriber()
        {
            using var world = CreateWorldWithBridge(out var healthGroup, out var bridge);
            var em = world.EntityManager;

            var spec = HealthSpec.Create(100f);
            var target = HealthFactory.Create(em, in spec);
            var disposableEntity = HealthFactory.Create(em, in spec);
            var counterHitApplied = false;

            using var sub = bridge
                .Stream.OnDamaged.ForEntity(target)
                .Subscribe(ev =>
                {
                    if (!counterHitApplied)
                    {
                        counterHitApplied = true;
                        HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(target), 20f);
                        em.DestroyEntity(disposableEntity);
                    }
                });

            HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(target), 10f);
            world.SetTime(new TimeData(0.016, 0.016f));
            healthGroup.Update();
            bridge.Update();

            Assert.That(em.Exists(disposableEntity), Is.False);
            Assert.That(em.GetComponentData<HealthState>(target).Current, Is.EqualTo(90f).Within(1e-5f));

            // 再入投入されたダメージは次のフレームで安全に処理される
            world.SetTime(new TimeData(0.032, 0.016f));
            healthGroup.Update();
            bridge.Update();

            Assert.That(em.GetComponentData<HealthState>(target).Current, Is.EqualTo(70f).Within(1e-5f));
        }
    }
}
#endif
