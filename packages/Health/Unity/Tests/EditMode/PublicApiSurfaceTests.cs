using System;
using System.Linq;
using NUnit.Framework;

namespace UnityKits.Health.Tests
{
    [TestFixture]
    public sealed class PublicApiSurfaceTests
    {
        [Test]
        public void CoreAssembly_ExposesExpectedPublicTypes()
        {
            var assembly = typeof(HealthState).Assembly;
            var publicTypeNames = assembly
                .GetExportedTypes()
                .Select(t => t.FullName)
                .Where(n => n is not null)
                .ToHashSet(StringComparer.Ordinal);

            var expected = new[]
            {
                "UnityKits.Health.HealthLifeState",
                "UnityKits.Health.HealthFlags",
                "UnityKits.Health.MaxHealthChangePolicy",
                "UnityKits.Health.HealthState",
                "UnityKits.Health.HealthConfig",
                "UnityKits.Health.HealthDeadTag",
                "UnityKits.Health.HealthInvulnerableTag",
                "UnityKits.Health.DamageFlags",
                "UnityKits.Health.HealFlags",
                "UnityKits.Health.HealthLifecycleCommand",
                "UnityKits.Health.HealthModifierTarget",
                "UnityKits.Health.HealthModifierOp",
                "UnityKits.Health.DamageRequest",
                "UnityKits.Health.HealRequest",
                "UnityKits.Health.HealthLifecycleRequest",
                "UnityKits.Health.HealthModifier",
                "UnityKits.Health.HealthEventSingleton",
                "UnityKits.Health.HealthDamagedEvent",
                "UnityKits.Health.HealthHealedEvent",
                "UnityKits.Health.HealthDiedEvent",
                "UnityKits.Health.HealthRevivedEvent",
                "UnityKits.Health.HealthMaxChangedEvent",
                "UnityKits.Health.HealthSpec",
                "UnityKits.Health.HealthFactory",
                "UnityKits.Health.HealthCommands",
                "UnityKits.Health.HealthMath",
                "UnityKits.Health.HealthAuthoring",
                "UnityKits.Health.HealthBaker",
                "UnityKits.Health.HealthSystemGroup",
                "UnityKits.Health.HealthEventClearSystem",
                "UnityKits.Health.HealthTimerSystem",
                "UnityKits.Health.HealthLifecyclePreSystem",
                "UnityKits.Health.HealthDamageSystem",
                "UnityKits.Health.HealthHealSystem",
                "UnityKits.Health.HealthKillSystem",
            };

            foreach (var typeName in expected)
            {
                Assert.That(publicTypeNames.Contains(typeName), Is.True, $"公開型 {typeName} が見つかりません");
            }
        }
    }
}
