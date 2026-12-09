using NUnit.Framework;
using Unity.Entities;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthCorePipelineTests
    {
        [Test]
        public void Damage_ReducesHealthAndEmitsDamagedEvent()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f);
            var target = world.CreateEntity(in spec);
            var attacker = world.EntityManager.CreateEntity();

            HealthCommands.EnqueueDamage(
                world.EntityManager.GetBuffer<DamageRequest>(target),
                25f,
                attacker,
                DamageFlags.None,
                42u
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(75f).Within(1e-5f));
            Assert.That(state.IsAlive, Is.True);
            Assert.That(world.EntityManager.IsComponentEnabled<HealthDeadTag>(target), Is.False);

            var events = world.GetEvents<HealthDamagedEvent>();
            Assert.That(events.Length, Is.EqualTo(1));
            Assert.That(events[0].Target, Is.EqualTo(target));
            Assert.That(events[0].Instigator, Is.EqualTo(attacker));
            Assert.That(events[0].RawAmount, Is.EqualTo(25f).Within(1e-5f));
            Assert.That(events[0].AppliedHealthDamage, Is.EqualTo(25f).Within(1e-5f));
            Assert.That(events[0].AppliedShieldDamage, Is.EqualTo(0f));
            Assert.That(events[0].OverkillAmount, Is.EqualTo(0f));
            Assert.That(events[0].RemainingHealth, Is.EqualTo(75f).Within(1e-5f));
            Assert.That(events[0].WasBlockedByInvulnerability, Is.False);
            Assert.That(events[0].Tag, Is.EqualTo(42u));
        }

        [Test]
        public void Heal_RestoresHealthClampedToMaxAndEmitsHealedEvent()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 60f);
            var target = world.CreateEntity(in spec);
            var healer = world.EntityManager.CreateEntity();

            HealthCommands.EnqueueHeal(
                world.EntityManager.GetBuffer<HealRequest>(target),
                50f,
                healer,
                HealFlags.None,
                7u
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(100f).Within(1e-5f));

            var events = world.GetEvents<HealthHealedEvent>();
            Assert.That(events.Length, Is.EqualTo(1));
            Assert.That(events[0].Target, Is.EqualTo(target));
            Assert.That(events[0].Instigator, Is.EqualTo(healer));
            Assert.That(events[0].AppliedAmount, Is.EqualTo(40f).Within(1e-5f));
            Assert.That(events[0].OverhealAmount, Is.EqualTo(10f).Within(1e-5f));
            Assert.That(events[0].RemainingHealth, Is.EqualTo(100f).Within(1e-5f));
            Assert.That(events[0].Tag, Is.EqualTo(7u));
        }

        [Test]
        public void Heal_WithAllowOverheal_ExceedsMaxHealth()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 90f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueHeal(
                world.EntityManager.GetBuffer<HealRequest>(target),
                30f,
                flags: HealFlags.AllowOverheal
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(120f).Within(1e-5f));

            var events = world.GetEvents<HealthHealedEvent>();
            Assert.That(events.Length, Is.EqualTo(1));
            Assert.That(events[0].AppliedAmount, Is.EqualTo(30f).Within(1e-5f));
            Assert.That(events[0].OverhealAmount, Is.EqualTo(20f).Within(1e-5f));
        }

        [Test]
        public void LethalDamage_TransitionsToDeadAndEnablesDeadTag()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 30f);
            var target = world.CreateEntity(in spec);
            var attacker = world.EntityManager.CreateEntity();

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 50f, attacker, tag: 99u);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(0f));
            Assert.That(state.LifeState, Is.EqualTo(HealthLifeState.Dead));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthDeadTag>(target), Is.True);

            var died = world.GetEvents<HealthDiedEvent>();
            Assert.That(died.Length, Is.EqualTo(1));
            Assert.That(died[0].Target, Is.EqualTo(target));
            Assert.That(died[0].Instigator, Is.EqualTo(attacker));
            Assert.That(died[0].OverkillAmount, Is.EqualTo(20f).Within(1e-5f));
            Assert.That(died[0].Tag, Is.EqualTo(99u));
        }

        [Test]
        public void Revive_RestoresDeadEntityAndDisablesDeadTag()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 0f);
            var target = world.CreateEntity(in spec);
            Assert.That(world.EntityManager.IsComponentEnabled<HealthDeadTag>(target), Is.True);

            HealthCommands.EnqueueRevive(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(target),
                restoredHealth: 60f
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsAlive, Is.True);
            Assert.That(state.Current, Is.EqualTo(60f).Within(1e-5f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthDeadTag>(target), Is.False);

            var revived = world.GetEvents<HealthRevivedEvent>();
            Assert.That(revived.Length, Is.EqualTo(1));
            Assert.That(revived[0].Target, Is.EqualTo(target));
            Assert.That(revived[0].RestoredHealth, Is.EqualTo(60f).Within(1e-5f));
            Assert.That(revived[0].MaxHealth, Is.EqualTo(100f).Within(1e-5f));
        }

        [Test]
        public void Kill_BypassesInvulnerabilityAndShield()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, maxShield: 50f, initialShield: 50f, flags: HealthFlags.Invulnerable);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueKill(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target), tag: 5u);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsDead, Is.True);
            Assert.That(state.Current, Is.EqualTo(0f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthDeadTag>(target), Is.True);

            var died = world.GetEvents<HealthDiedEvent>();
            Assert.That(died.Length, Is.EqualTo(1));
            Assert.That(died[0].Tag, Is.EqualTo(5u));
        }

        [Test]
        public void InvulnerabilityTimer_ExpiresAndSyncsTag()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialInvulnerabilityDuration: 0.5f);
            var target = world.CreateEntity(in spec);
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.True);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 20f);
            world.Step(0.25f);

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(100f).Within(1e-5f));
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.True);
            Assert.That(world.GetEvents<HealthDamagedEvent>()[0].WasBlockedByInvulnerability, Is.True);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 20f);
            world.Step(0.3f);

            state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(0f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.False);
            Assert.That(state.Current, Is.EqualTo(80f).Within(1e-5f));
        }

        [Test]
        public void HitInvulnerabilityDuration_BlocksSubsequentHitsInSameFrame()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, hitInvulnerabilityDuration: 1.0f);
            var target = world.CreateEntity(in spec);
            var buf = world.EntityManager.GetBuffer<DamageRequest>(target);

            HealthCommands.EnqueueDamage(buf, 15f);
            HealthCommands.EnqueueDamage(buf, 15f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(85f).Within(1e-5f));
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.True);

            var events = world.GetEvents<HealthDamagedEvent>();
            Assert.That(events.Length, Is.EqualTo(2));
            Assert.That(events[0].WasBlockedByInvulnerability, Is.False);
            Assert.That(events[1].WasBlockedByInvulnerability, Is.True);
        }

        [Test]
        public void Events_AreClearedAtStartOfNextStep()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 10f);
            world.Step();
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(1));

            world.Step();
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(0));
        }
    }
}
