using NUnit.Framework;
using Unity.Entities;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class HealthModifierAndShieldTests
    {
        [Test]
        public void Modifiers_ApplyInAscendingOrderAndPreserveInsertionOrderOnTie()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(1000f);
            var target = world.CreateEntity(in spec);
            var mods = world.EntityManager.GetBuffer<HealthModifier>(target);

            // 挿入順と異なる Order で登録：
            // Order 10 (Multiply 2) -> Order 0 (FlatAdd +10) -> Order 0 (Multiply 0.5) -> Order 20 (ClampMax 100)
            // 計算：base 50 -> (Order 0: +10 = 60, *0.5 = 30) -> (Order 10: *2 = 60) -> (Order 20: min(60, 100) = 60)
            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.Multiply, 2f, order: 10);
            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.FlatAdd, 10f, order: 0);
            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.Multiply, 0.5f, order: 0);
            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.ClampMax, 100f, order: 20);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 50f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(940f).Within(1e-4f));
        }

        [Test]
        public void TimedModifiers_ExpireAfterDurationAndKeepPermanentOnes()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(200f);
            var target = world.CreateEntity(in spec);
            var mods = world.EntityManager.GetBuffer<HealthModifier>(target);

            HealthCommands.AddModifier(
                mods,
                HealthModifierTarget.Damage,
                HealthModifierOp.Multiply,
                2f,
                durationSeconds: 0.5f,
                tag: 1u
            );
            HealthCommands.AddModifier(
                mods,
                HealthModifierTarget.Damage,
                HealthModifierOp.FlatAdd,
                5f,
                durationSeconds: HealthModifier.PermanentDuration,
                tag: 2u
            );

            // 0.2 秒経過：時限モディファイアはまだ有効 (10 * 2 + 5 = 25)
            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 10f);
            world.Step(0.2f);
            Assert.That(
                world.EntityManager.GetComponentData<HealthState>(target).Current,
                Is.EqualTo(175f).Within(1e-4f)
            );

            // さらに 0.4 秒経過：時限モディファイア失効、永続のみ残存 (10 + 5 = 15)
            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 10f);
            world.Step(0.4f);
            Assert.That(
                world.EntityManager.GetComponentData<HealthState>(target).Current,
                Is.EqualTo(160f).Within(1e-4f)
            );
            Assert.That(world.EntityManager.GetBuffer<HealthModifier>(target).Length, Is.EqualTo(1));
        }

        [Test]
        public void Shield_AbsorbsDamageBeforeHealthAndRespectsBypassFlags()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, maxShield: 40f, initialShield: 40f);
            var target = world.CreateEntity(in spec);

            HealthCommands.EnqueueDamage(world.EntityManager.GetBuffer<DamageRequest>(target), 60f);
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Shield, Is.EqualTo(0f));
            Assert.That(state.Current, Is.EqualTo(80f).Within(1e-5f));

            var ev = world.GetEvents<HealthDamagedEvent>()[0];
            Assert.That(ev.AppliedShieldDamage, Is.EqualTo(40f).Within(1e-5f));
            Assert.That(ev.AppliedHealthDamage, Is.EqualTo(20f).Within(1e-5f));

            // シールド再付与後、BypassShield で貫通
            HealthCommands.EnqueueSetShield(world.EntityManager.GetBuffer<HealthLifecycleRequest>(target), 30f);
            HealthCommands.EnqueueDamage(
                world.EntityManager.GetBuffer<DamageRequest>(target),
                25f,
                flags: DamageFlags.BypassShield
            );
            world.Step();

            state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Shield, Is.EqualTo(30f).Within(1e-5f));
            Assert.That(state.Current, Is.EqualTo(55f).Within(1e-5f));
        }

        [Test]
        public void BypassFlags_IgnoreInvulnerabilityAndModifiers()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f, flags: HealthFlags.Invulnerable);
            var target = world.CreateEntity(in spec);
            HealthCommands.AddModifier(
                world.EntityManager.GetBuffer<HealthModifier>(target),
                HealthModifierTarget.Damage,
                HealthModifierOp.Multiply,
                0f
            );

            HealthCommands.EnqueueDamage(
                world.EntityManager.GetBuffer<DamageRequest>(target),
                35f,
                flags: DamageFlags.BypassInvulnerability | DamageFlags.BypassModifiers
            );
            world.Step();

            var state = world.EntityManager.GetComponentData<HealthState>(target);
            Assert.That(state.Current, Is.EqualTo(65f).Within(1e-5f));
        }

        [Test]
        public void MaxHealthChangePolicies_AdjustCurrentAccordingToPolicy()
        {
            using var world = new HealthTestWorld();

            // KeepCurrentClamped
            var clampedSpec = HealthSpec.Create(100f, initialHealth: 80f);
            var clampedEntity = world.CreateEntity(in clampedSpec);
            HealthCommands.EnqueueSetMaxHealth(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(clampedEntity),
                50f,
                MaxHealthChangePolicy.KeepCurrentClamped
            );

            // KeepRatio
            var ratioSpec = HealthSpec.Create(100f, initialHealth: 50f);
            var ratioEntity = world.CreateEntity(in ratioSpec);
            HealthCommands.EnqueueSetMaxHealth(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(ratioEntity),
                200f,
                MaxHealthChangePolicy.KeepRatio
            );

            // KeepDelta
            var deltaSpec = HealthSpec.Create(100f, initialHealth: 60f);
            var deltaEntity = world.CreateEntity(in deltaSpec);
            HealthCommands.EnqueueSetMaxHealth(
                world.EntityManager.GetBuffer<HealthLifecycleRequest>(deltaEntity),
                130f,
                MaxHealthChangePolicy.KeepDelta
            );

            world.Step();

            var clampedState = world.EntityManager.GetComponentData<HealthState>(clampedEntity);
            Assert.That(clampedState.Max, Is.EqualTo(50f).Within(1e-5f));
            Assert.That(clampedState.Current, Is.EqualTo(50f).Within(1e-5f));

            var ratioState = world.EntityManager.GetComponentData<HealthState>(ratioEntity);
            Assert.That(ratioState.Max, Is.EqualTo(200f).Within(1e-5f));
            Assert.That(ratioState.Current, Is.EqualTo(100f).Within(1e-5f));

            var deltaState = world.EntityManager.GetComponentData<HealthState>(deltaEntity);
            Assert.That(deltaState.Max, Is.EqualTo(130f).Within(1e-5f));
            Assert.That(deltaState.Current, Is.EqualTo(90f).Within(1e-5f));

            Assert.That(world.GetEvents<HealthMaxChangedEvent>().Length, Is.EqualTo(3));
        }

        [Test]
        public void RemoveModifiersByTag_RemovesOnlyMatchingModifiers()
        {
            using var world = new HealthTestWorld();
            var spec = HealthSpec.Create(100f);
            var target = world.CreateEntity(in spec);
            var mods = world.EntityManager.GetBuffer<HealthModifier>(target);

            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.FlatAdd, 5f, tag: 10u);
            HealthCommands.AddModifier(mods, HealthModifierTarget.Damage, HealthModifierOp.FlatAdd, 10f, tag: 20u);
            HealthCommands.AddModifier(mods, HealthModifierTarget.Heal, HealthModifierOp.Multiply, 2f, tag: 10u);

            var removed = HealthCommands.RemoveModifiersByTag(mods, 10u);
            Assert.That(removed, Is.EqualTo(2));
            Assert.That(mods.Length, Is.EqualTo(1));
            Assert.That(mods[0].Tag, Is.EqualTo(20u));
        }
    }
}
