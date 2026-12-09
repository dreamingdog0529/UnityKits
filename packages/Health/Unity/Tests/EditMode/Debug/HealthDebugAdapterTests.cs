#if UNITYKITS_HEALTH_DEBUG
using System.Threading.Tasks;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using UnityKits.Debug.Signals;

namespace UnityKits.Health.Debug.Tests
{
    [TestFixture]
    public sealed class HealthDebugAdapterTests
    {
        private static World CreateWorld(out HealthSystemGroup healthGroup)
        {
            var world = new World("HealthDebugTestWorld");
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
        public async Task DebugProvider_CapturesSummaryAndExecutesCommandsViaSignalHost()
        {
            using var world = CreateWorld(out var healthGroup);
            var em = world.EntityManager;

            var aliveSpec = HealthSpec.Create(100f, initialHealth: 80f, maxShield: 20f, initialShield: 10f);
            var deadSpec = HealthSpec.Create(100f, initialHealth: 0f);
            var invulnSpec = HealthSpec.Create(100f, flags: HealthFlags.Invulnerable);

            var e1 = HealthFactory.Create(em, in aliveSpec);
            HealthFactory.Create(em, in deadSpec);
            HealthFactory.Create(em, in invulnSpec);

            var provider = new HealthDebugProvider(world) { SelectedEntity = e1 };
            using var host = SignalHost.Create().Build();
            using (provider.Bind(host))
            {
                host.TryGetSection("health", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section!.Data.HasValue, Is.True);
                Assert.That(section.Data!.Value.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
                Assert.That(section.Data.Value.GetProperty("aliveCount").GetInt32(), Is.EqualTo(2));
                Assert.That(section.Data.Value.GetProperty("deadCount").GetInt32(), Is.EqualTo(1));
                Assert.That(section.Data.Value.GetProperty("invulnerableCount").GetInt32(), Is.EqualTo(1));

                Assert.That((await host.SetValueAsync("health.amount", 25.0)).IsSuccess, Is.True);
                Assert.That((await host.InvokeAsync("health.damage")).IsSuccess, Is.True);

                world.SetTime(new TimeData(0.016, 0.016f));
                healthGroup.Update();

                // シールド 10 吸収 + 体力 15 減少 -> 残り体力 65
                Assert.That(provider.TryCaptureEntity(e1, out var snap), Is.True);
                Assert.That(snap.Shield, Is.EqualTo(0f));
                Assert.That(snap.Current, Is.EqualTo(65f).Within(1e-5f));

                Assert.That((await host.InvokeAsync("health.heal")).IsSuccess, Is.True);
                world.SetTime(new TimeData(0.032, 0.016f));
                healthGroup.Update();
                Assert.That(em.GetComponentData<HealthState>(e1).Current, Is.EqualTo(90f).Within(1e-5f));

                Assert.That((await host.SetValueAsync("health.invulnerable", true)).IsSuccess, Is.True);
                world.SetTime(new TimeData(0.048, 0.016f));
                healthGroup.Update();
                Assert.That(em.GetComponentData<HealthState>(e1).HasPermanentInvulnerability, Is.True);

                Assert.That((await host.InvokeAsync("health.kill")).IsSuccess, Is.True);
                world.SetTime(new TimeData(0.064, 0.016f));
                healthGroup.Update();
                Assert.That(em.GetComponentData<HealthState>(e1).IsDead, Is.True);

                Assert.That((await host.InvokeAsync("health.revive")).IsSuccess, Is.True);
                world.SetTime(new TimeData(0.080, 0.016f));
                healthGroup.Update();
                Assert.That(em.GetComponentData<HealthState>(e1).IsAlive, Is.True);
            }
        }

        [Test]
        public void DebugAdapter_ReadOnlyCapture_DoesNotMutateEmptyWorld()
        {
            using var emptyWorld = new World("EmptyHealthDebugWorld");
            using var host = SignalHost.Create().Build();
            using (host.BindHealthDebug(emptyWorld))
            {
                host.TryGetSection("health", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section!.Data!.Value.GetProperty("worldCreated").GetBoolean(), Is.True);
                Assert.That(section.Data.Value.GetProperty("totalCount").GetInt32(), Is.EqualTo(0));
                Assert.That(HealthFactory.TryGetEventSingleton(emptyWorld.EntityManager, out _), Is.False);
            }
        }
    }
}
#endif
