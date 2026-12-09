#if UNITYKITS_PROJECTILES_DEBUG
using System.Threading.Tasks;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityKits.Debug.Signals;
using UnityKits.Projectiles.Debug;

namespace UnityKits.Projectiles.Tests
{
    [TestFixture]
    public sealed class ProjectileDebugPlayModeTests
    {
        [TearDown]
        public void TearDown()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            var em = world.EntityManager;
            em.CompleteAllTrackedJobs();

            using var projQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>());
            if (!projQuery.IsEmpty)
            {
                em.DestroyEntity(projQuery);
            }

            if (ProjectileFactory.TryGetSingletonEntity(em, out var singleton))
            {
                em.SetComponentData(singleton, ProjectileTimeScale.Default);
                em.GetBuffer<ProjectileHitEvent>(singleton).Clear();
                em.GetBuffer<ProjectileExpiredEvent>(singleton).Clear();
                em.GetBuffer<ProjectileBeamSegment>(singleton).Clear();
                em.GetBuffer<ProjectileBeamRequest>(singleton).Clear();
            }
        }

        [Test]
        public async Task DebugAdapter_CapturesSnapshotAndExecutesControls()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;
            var singleton = ProjectileFactory.EnsureSingleton(em);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 5f);
            ProjectileFactory.Create(em, in desc);
            ProjectileFactory.Create(em, in desc);

            using var hub = SignalHost.Create().Build();
            using (hub.BindProjectilesDebug(world))
            {
                hub.TryGetSection("projectiles", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section.Data.HasValue, Is.True);
                Assert.That(section.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(2));
                Assert.That(section.Data.Value.GetProperty("worldCreated").GetBoolean(), Is.True);

                var scaleResult = await hub.SetValueAsync("projectiles.timeScale", 0.5);
                Assert.That(scaleResult.IsSuccess, Is.True);
                Assert.That(em.GetComponentData<ProjectileTimeScale>(singleton).Scale, Is.EqualTo(0.5f).Within(1e-4f));

                var pauseResult = await hub.SetValueAsync("projectiles.paused", true);
                Assert.That(pauseResult.IsSuccess, Is.True);
                Assert.That(em.GetComponentData<ProjectileTimeScale>(singleton).IsPaused, Is.True);

                var clearResult = await hub.InvokeAsync("projectiles.clearAll");
                Assert.That(clearResult.IsSuccess, Is.True);

                hub.TryGetSection("projectiles", out var afterClear);
                Assert.That(afterClear.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(0));
            }
        }

        [Test]
        public void DebugAdapter_ReadOnlyCapture_DoesNotCreateSingletonInEmptyWorld()
        {
            using var emptyWorld = new World("EmptyDebugCheckWorld");
            using var hub = SignalHost.Create().Build();
            using (hub.BindProjectilesDebug(emptyWorld))
            {
                hub.TryGetSection("projectiles", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section.Data.HasValue, Is.True);
                Assert.That(section.Data.Value.GetProperty("worldCreated").GetBoolean(), Is.True);
                Assert.That(section.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(0));
                Assert.That(section.Data.Value.GetProperty("timeScale").GetDouble(), Is.EqualTo(1.0).Within(1e-5));
                Assert.That(section.Data.Value.GetProperty("paused").GetBoolean(), Is.False);
                Assert.That(
                    ProjectileFactory.TryGetSingletonEntity(emptyWorld.EntityManager, out _),
                    Is.False,
                    "読み取り専用スナップショットでシングルトンが副作用生成されないこと"
                );
            }
        }
    }
}
#endif
