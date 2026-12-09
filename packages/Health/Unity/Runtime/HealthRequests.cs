using System;
using Unity.Entities;

namespace UnityKits.Health
{
    [Flags]
    public enum DamageFlags : byte
    {
        None = 0,
        BypassInvulnerability = 1 << 0,
        BypassShield = 1 << 1,
        BypassModifiers = 1 << 2,
    }

    [Flags]
    public enum HealFlags : byte
    {
        None = 0,
        AllowOverheal = 1 << 0,
        BypassModifiers = 1 << 1,
    }

    public enum HealthLifecycleCommand : byte
    {
        SetMaxHealth = 0,
        SetMaxShield = 1,
        SetShield = 2,
        Revive = 3,
        Kill = 4,
        SetInvulnerable = 5,
        GrantInvulnerabilityDuration = 6,
    }

    public enum HealthModifierTarget : byte
    {
        Damage = 0,
        Heal = 1,
    }

    public enum HealthModifierOp : byte
    {
        FlatAdd = 0,
        Multiply = 1,
        ClampMin = 2,
        ClampMax = 3,
    }

    [InternalBufferCapacity(4)]
    public struct DamageRequest : IBufferElementData
    {
        public float Amount;
        public Entity Instigator;
        public DamageFlags Flags;
        public uint Tag;
    }

    [InternalBufferCapacity(4)]
    public struct HealRequest : IBufferElementData
    {
        public float Amount;
        public Entity Instigator;
        public HealFlags Flags;
        public uint Tag;
    }

    [InternalBufferCapacity(4)]
    public struct HealthLifecycleRequest : IBufferElementData
    {
        public HealthLifecycleCommand Kind;
        public float Value;
        public float SecondaryValue;
        public MaxHealthChangePolicy Policy;
        public Entity Instigator;
        public uint Tag;
    }

    [InternalBufferCapacity(4)]
    public struct HealthModifier : IBufferElementData
    {
        public const float PermanentDuration = -1f;

        public short Order;
        public HealthModifierTarget Target;
        public HealthModifierOp Operation;
        public float Value;
        public float RemainingDuration;
        public uint Tag;

        public readonly bool IsPermanent => RemainingDuration < 0f;
    }
}
