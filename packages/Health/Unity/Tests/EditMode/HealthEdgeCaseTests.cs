using System;
using NUnit.Framework;
using Unity.Entities;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthEdgeCaseTests
    {
        [Test]
        public void NonFiniteAndNegativeRequests_AreIgnoredSafely()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 50f, hitInvulnerabilityDuration: 1f);
            var target = world.CreateEntity(in spec);

            var dmgBuf = world.EntityManager.GetBuffer<DamageRequest>(target);
            HealthCommands.EnqueueDamage(dmgBuf, float.NaN);
            HealthCommands.EnqueueDamage(dmgBuf, float.PositiveInfinity);
            HealthCommands.EnqueueDamage(dmgBuf, float.NegativeInfinity);
            HealthCommands.EnqueueDamage(dmgBuf, -20f);
            HealthCommands.EnqueueDamage(dmgBuf, 0f);

            var healBuf = world.EntityManager.GetBuffer<HealRequest>(target);
            HealthCommands.EnqueueHeal(healBuf, float.NaN);
            HealthCommands.EnqueueHeal(healBuf, float.PositiveInfinity);
            HealthCommands.EnqueueHeal(healBuf, -15f);
            HealthCommands.EnqueueHeal(healBuf, 0f);

            var lifeBuf = world.EntityManager.GetBuffer<HealthLifecycleRequest>(target);
            HealthCommands.EnqueueSetMaxHealth(lifeBuf, 0f);
            HealthCommands.EnqueueSetMaxHealth(lifeBuf, -10f);
            HealthCommands.EnqueueSetMaxHealth(lifeBuf, float.NaN);

            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(50f).Within(1e-5f));
            Assert.That(state.Max, Is.EqualTo(100f).Within(1e-5f));
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(0f));
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(0));
            Assert.That(world.GetEvents<HealthHealedEvent>().Length, Is.EqualTo(0));
            Assert.That(world.GetEvents<HealthMaxChangedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void MultiHitOverkillInSameFrame_EmitsDiedEventOnlyOnce()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 40f);
            var target = world.CreateEntity(in spec);
            var dmgBuf = world.EntityManager.GetBuffer<DamageRequest>(target);

            HealthCommands.EnqueueDamage(dmgBuf, 50f, tag: 1u);
            HealthCommands.EnqueueDamage(dmgBuf, 50f, tag: 2u);
            HealthCommands.EnqueueDamage(dmgBuf, 50f, tag: 3u);
            world.Step();

            Assert.That(world.GetEvents<HealthDiedEvent>().Length, Is.EqualTo(1));
            Assert.That(world.GetEvents<HealthDiedEvent>()[0].Tag, Is.EqualTo(1u));
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(1));
        }

        [Test]
        public void HealWhileDead_IsIgnoredUntilRevived()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 0f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueHeal(world.EntityManager.GetBuffer<HealRequest>(target), 50f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsDead, Is.True);
            Assert.That(state.Current, Is.EqualTo(0f));
            Assert.That(world.GetEvents<HealthHealedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateTransitions_ReviveAliveAndKillDead_AreNoOps()
        {
            using var world = new HealthTestWorld();
            var aliveSpec = HealthSpec.Create(100f, initialHealth: 50f);
            var alive = world.CreateEntity(in aliveSpec);
            var deadSpec = HealthSpec.Create(100f, initialHealth: 0f);
            var dead = world.CreateEntity(in deadSpec);

            HealthCommands.EnqueueRevive(world.EntityManager.GetBuffer<HealthLifecycleRequest>(alive), 100f);
            HealthCommands.EnqueueKill(world.EntityManager.GetBuffer<HealthLifecycleRequest>(dead));
            world.Step();

            Assert.That(
                world.EntityManager.GetComponentData<HealthState>(alive).Current,
                Is.EqualTo(50f).Within(1e-5f)
            );
            Assert.That(world.GetEvents<HealthRevivedEvent>().Length, Is.EqualTo(0));
            Assert.That(world.GetEvents<HealthDiedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void KeepRatio_DoesNotAccidentallyKillAliveEntityOnTinyMaxHealth()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(1e20f, initialHealth: 1e-20f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueSetMaxHealth(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(target),
                1f,
                MaxHealthChangePolicy.KeepRatio
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsAlive, Is.True);
            Assert.That(state.Current, Is.GreaterThan(0f));
        }

        [Test]
        public void FactoryCreate_ThrowsOnInvalidSpec()
        {
            using var world = new HealthTestWorld();

            Assert.Throws<ArgumentOutOfRangeException>(() => HealthSpec.Create(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => HealthSpec.Create(-10f));
            Assert.Throws<ArgumentOutOfRangeException>(() => HealthSpec.Create(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => HealthSpec.Create(100f, initialHealth: -1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => HealthSpec.Create(100f, maxShield: -5f));

            var invalidSpec = new HealthSpec(0f);
            Assert.Throws<ArgumentOutOfRangeException>(() => HealthFactory.Create(world.EntityManager, in invalidSpec));
        }

        [Test]
        public void MinEffectiveDelta_SuppressesNoiseChanges()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(
                100f,
                initialHealth: 50f,
                minEffectiveDelta: 0.5f,
                hitInvulnerabilityDuration: 1f
            );
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 0.25f);
            HealthCommands.EnqueueHeal(world.EntityManager.GetBuffer<HealRequest>(target), 0.25f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(50f).Within(1e-5f));
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(0f));
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(0));
            Assert.That(world.GetEvents<HealthHealedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void SameFrameReviveAndDamage_AppliesReviveBeforeDamage()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 0f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueRevive(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target), 80f);
            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 30f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsAlive, Is.True);
            Assert.That(state.Current, Is.EqualTo(50f).Within(1e-5f));
            Assert.That(world.GetEvents<HealthRevivedEvent>().Length, Is.EqualTo(1));
            Assert.That(world.GetEvents<HealthDamagedEvent>().Length, Is.EqualTo(1));
        }

        [Test]
        public void SetMaxHealth_UsesConfigDefaultPolicyWhenOmitted()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(
                100f,
                initialHealth: 50f,
                defaultMaxChangePolicy: MaxHealthChangePolicy.KeepRatio
            );
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueSetMaxHealth(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target), 200f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Max, Is.EqualTo(200f).Within(1e-5f));
            Assert.That(state.Current, Is.EqualTo(100f).Within(1e-5f));
        }

        [Test]
        public void KeepDelta_LargeMaxReduction_DoesNotProduceZeroHealthAliveState()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 20f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueSetMaxHealth(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(target),
                50f,
                MaxHealthChangePolicy.KeepDelta
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsAlive, Is.True);
            Assert.That(state.Current, Is.GreaterThan(0f));
        }

        [Test]
        public void HealNearMax_BelowMinEffectiveDelta_DoesNotMutateCurrentOrEmitEvent()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 99.8f, minEffectiveDelta: 0.5f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueHeal(world.EntityManager.GetBuffer<HealRequest>(target), 10f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(99.8f).Within(1e-5f));
            Assert.That(world.GetEvents<HealthHealedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void Revive_NonFiniteArguments_AreIgnored()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 0f, flags: HealthFlags.AllowOverheal);
            var target = world.CreateEntity(in spec);
            var lifeBuf = world.EntityManager.GetBuffer<HealthLifecycleRequest>(target);

            HealthCommands.EnqueueRevive(lifeBuf, float.PositiveInfinity);
            HealthCommands.EnqueueRevive(lifeBuf, float.NaN);
            HealthCommands.EnqueueReviveByRatio(lifeBuf, float.NaN);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.IsDead, Is.True);
            Assert.That(world.GetEvents<HealthRevivedEvent>().Length, Is.EqualTo(0));
        }

        [Test]
        public void SameFrameLethalDamageAndKill_EmitsDiedEventOnce()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, initialHealth: 20f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 50f);
            HealthCommands.EnqueueKill(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target));
            world.Step();

            Assert.That(world.EntityManager.GetComponentData<HealthState>(target).IsDead, Is.True);
            Assert.That(world.GetEvents<HealthDiedEvent>().Length, Is.EqualTo(1));
        }

        [Test]
        public void PermanentAndTimedInvulnerability_KeepTagEnabledUntilBothCleared()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, flags: HealthFlags.Invulnerable, initialInvulnerabilityDuration: 1.0f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueSetInvulnerable(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target), false);
            world.Step(0.25f);

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.HasPermanentInvulnerability, Is.False);
            Assert.That(state.InvulnerabilityRemaining, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.True);

            world.Step(1.0f);
            Assert.That(world.EntityManager.IsComponentEnabled<HealthInvulnerableTag>(target), Is.False);
        }

        [Test]
        public void Modifiers_OverStackThreshold_UseFallbackAndPreserveOrder()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(10000f);
            var target = world.CreateEntity(in spec);
            var mods = world.EntityManager.GetBuffer<HealthModifier>(target);

            for (var i = 0; i < 140; i++)
            {
                HealthCommands.AddModifier(
                    mods,
                    HealthModifierTarget.Damage,
                    HealthModifierOp.FlatAdd,
                    1f,
                    order: (short)(140 - i)
                );
            }

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 10f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(9850f).Within(1e-3f));
        }
    }
}
