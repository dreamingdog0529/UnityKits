using System.Collections;
using NUnit.Framework;
using Unity.Entities;
using UnityEngine.TestTools;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthPlayModeTests
    {
        private Entity _createdEntity;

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
            if (_createdEntity != Entity.Null && em.Exists(_createdEntity))
            {
                em.DestroyEntity(_createdEntity);
            }

            _createdEntity = Entity.Null;
        }

        [UnityTest]
        public IEnumerator DefaultWorld_ProcessesDamageHealDeathAndReviveAcrossFrames()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;

            var spec = HealthSpec.Create(100f, maxShield: 20f, initialShield: 20f);
            _createdEntity = HealthFactory.Create(em, in spec);

            HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(_createdEntity), 50f);
            yield return null;

            var state = em.GetComponentData<HealthState>(_createdEntity);
            Assert.That(state.Shield, Is.EqualTo(0f));
            Assert.That(state.Current, Is.EqualTo(70f).Within(1e-4f));

            HealthCommands.EnqueueHeal(em.GetBuffer<HealRequest>(_createdEntity), 20f);
            yield return null;

            state = em.GetComponentData<HealthState>(_createdEntity);
            Assert.That(state.Current, Is.EqualTo(90f).Within(1e-4f));

            HealthCommands.EnqueueDamage(em.GetBuffer<DamageRequest>(_createdEntity), 120f);
            yield return null;

            state = em.GetComponentData<HealthState>(_createdEntity);
            Assert.That(state.IsDead, Is.True);
            Assert.That(em.IsComponentEnabled<HealthDeadTag>(_createdEntity), Is.True);

            HealthCommands.EnqueueRevive(em.GetBuffer<HealthLifecycleRequest>(_createdEntity), 60f);
            yield return null;

            state = em.GetComponentData<HealthState>(_createdEntity);
            Assert.That(state.IsAlive, Is.True);
            Assert.That(state.Current, Is.EqualTo(60f).Within(1e-4f));
            Assert.That(em.IsComponentEnabled<HealthDeadTag>(_createdEntity), Is.False);
        }
    }
}
