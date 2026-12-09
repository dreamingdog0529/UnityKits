using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthAuthoringTests
    {
        [Test]
        public void AuthoringToSpec_ProducesExpectedStateAndConfig()
        {
            var go = new GameObject("HealthAuthoringTest");
            try
            {
                var authoring = go.AddComponent<HealthAuthoring>();
                authoring.MaxHealth = 200f;
                authoring.UseCustomInitialHealth = true;
                authoring.InitialHealth = 125f;
                authoring.MaxShield = 50f;
                authoring.InitialShield = 30f;
                authoring.StartInvulnerable = true;
                authoring.AllowOverheal = true;
                authoring.InitialInvulnerabilityDuration = 2.5f;
                authoring.DefaultMaxChangePolicy = MaxHealthChangePolicy.KeepRatio;
                authoring.HitInvulnerabilityDuration = 0.75f;
                authoring.MinEffectiveDelta = 0.01f;

                var spec = authoring.ToSpec();
                var state = spec.ToInitialState();
                var config = spec.ToConfig();

                Assert.That(state.Max, Is.EqualTo(200f).Within(1e-5f));
                Assert.That(state.Current, Is.EqualTo(125f).Within(1e-5f));
                Assert.That(state.MaxShield, Is.EqualTo(50f).Within(1e-5f));
                Assert.That(state.Shield, Is.EqualTo(30f).Within(1e-5f));
                Assert.That(state.HasPermanentInvulnerability, Is.True);
                Assert.That(state.AllowsOverheal, Is.True);
                Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(2.5f).Within(1e-5f));
                Assert.That(config.DefaultMaxChangePolicy, Is.EqualTo(MaxHealthChangePolicy.KeepRatio));
                Assert.That(config.HitInvulnerabilityDuration, Is.EqualTo(0.75f).Within(1e-5f));
                Assert.That(config.MinEffectiveDelta, Is.EqualTo(0.01f).Within(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FactoryWithEntityCommandBuffer_CreatesCompleteHealthEntity()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(150f, initialHealth: 100f, maxShield: 40f, initialShield: 20f);

            using (var ecb = new EntityCommandBuffer(Allocator.Temp))
            {
                HealthFactory.Create(ecb, in spec);
                ecb.Playback(world.EntityManager);
            }

            using var query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            Assert.That(query.CalculateEntityCount(), Is.EqualTo(1));

            var entity = query.GetSingletonEntity();
            var state = world.EntityManager.GetComponentData<HealthState>(entity);
            Assert.That(state.Max, Is.EqualTo(150f).Within(1e-5f));
            Assert.That(state.Current, Is.EqualTo(100f).Within(1e-5f));
            Assert.That(state.Shield, Is.EqualTo(20f).Within(1e-5f));
            Assert.That(world.EntityManager.HasBuffer<DamageRequest>(entity), Is.True);
            Assert.That(world.EntityManager.HasBuffer<HealRequest>(entity), Is.True);
            Assert.That(world.EntityManager.HasBuffer<HealthLifecycleRequest>(entity), Is.True);
            Assert.That(world.EntityManager.HasBuffer<HealthModifier>(entity), Is.True);
        }
    }
}
