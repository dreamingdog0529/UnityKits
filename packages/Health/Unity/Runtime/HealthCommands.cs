using Unity.Entities;

namespace UnityKits.Health
{
    public static class HealthCommands
    {
        public static void EnqueueDamage(
            DynamicBuffer<DamageRequest> buffer,
            float amount,
            Entity instigator = default,
            DamageFlags flags = DamageFlags.None,
            uint tag = 0
        )
        {
            buffer.Add(
                new DamageRequest
                {
                    Amount = amount,
                    Instigator = instigator,
                    Flags = flags,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueHeal(
            DynamicBuffer<HealRequest> buffer,
            float amount,
            Entity instigator = default,
            HealFlags flags = HealFlags.None,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealRequest
                {
                    Amount = amount,
                    Instigator = instigator,
                    Flags = flags,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueSetMaxHealth(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float newMaxHealth,
            MaxHealthChangePolicy policy = MaxHealthChangePolicy.UseConfigDefault,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.SetMaxHealth,
                    Value = newMaxHealth,
                    SecondaryValue = 0f,
                    Policy = policy,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueSetMaxShield(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float newMaxShield,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.SetMaxShield,
                    Value = newMaxShield,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueSetShield(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float newShield,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.SetShield,
                    Value = newShield,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueRevive(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float restoredHealth = 0f,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.Revive,
                    Value = 0f,
                    SecondaryValue = restoredHealth,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueReviveByRatio(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float healthRatio,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.Revive,
                    Value = healthRatio,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueKill(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.Kill,
                    Value = 0f,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueSetInvulnerable(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            bool invulnerable,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.SetInvulnerable,
                    Value = invulnerable ? 1f : 0f,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void EnqueueGrantInvulnerabilityDuration(
            DynamicBuffer<HealthLifecycleRequest> buffer,
            float durationSeconds,
            Entity instigator = default,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthLifecycleRequest
                {
                    Kind = HealthLifecycleCommand.GrantInvulnerabilityDuration,
                    Value = durationSeconds,
                    SecondaryValue = 0f,
                    Policy = MaxHealthChangePolicy.KeepCurrentClamped,
                    Instigator = instigator,
                    Tag = tag,
                }
            );
        }

        public static void AddModifier(
            DynamicBuffer<HealthModifier> buffer,
            HealthModifierTarget target,
            HealthModifierOp operation,
            float value,
            short order = 0,
            float durationSeconds = HealthModifier.PermanentDuration,
            uint tag = 0
        )
        {
            buffer.Add(
                new HealthModifier
                {
                    Order = order,
                    Target = target,
                    Operation = operation,
                    Value = value,
                    RemainingDuration = durationSeconds,
                    Tag = tag,
                }
            );
        }

        public static int RemoveModifiersByTag(DynamicBuffer<HealthModifier> buffer, uint tag)
        {
            var removed = 0;
            for (var i = buffer.Length - 1; i >= 0; i--)
            {
                if (buffer[i].Tag == tag)
                {
                    buffer.RemoveAt(i);
                    removed++;
                }
            }

            return removed;
        }
    }
}
