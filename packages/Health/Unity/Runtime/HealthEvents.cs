using Unity.Entities;

namespace UnityKits.Health
{
    public struct HealthEventSingleton : IComponentData { }

    [InternalBufferCapacity(16)]
    public struct HealthDamagedEvent : IBufferElementData
    {
        public Entity Target;
        public Entity Instigator;
        public float RawAmount;
        public float AppliedHealthDamage;
        public float AppliedShieldDamage;
        public float OverkillAmount;
        public float RemainingHealth;
        public float RemainingShield;
        public bool WasBlockedByInvulnerability;
        public uint Tag;
    }

    [InternalBufferCapacity(16)]
    public struct HealthHealedEvent : IBufferElementData
    {
        public Entity Target;
        public Entity Instigator;
        public float RawAmount;
        public float AppliedAmount;
        public float OverhealAmount;
        public float RemainingHealth;
        public uint Tag;
    }

    [InternalBufferCapacity(8)]
    public struct HealthDiedEvent : IBufferElementData
    {
        public Entity Target;
        public Entity Instigator;
        public float OverkillAmount;
        public uint Tag;
    }

    [InternalBufferCapacity(8)]
    public struct HealthRevivedEvent : IBufferElementData
    {
        public Entity Target;
        public Entity Instigator;
        public float RestoredHealth;
        public float MaxHealth;
    }

    [InternalBufferCapacity(8)]
    public struct HealthMaxChangedEvent : IBufferElementData
    {
        public Entity Target;
        public float PreviousMax;
        public float NewMax;
        public float PreviousCurrent;
        public float NewCurrent;
    }
}
