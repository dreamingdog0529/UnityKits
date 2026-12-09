using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Projectiles
{
    public struct ProjectileDesc
    {
        public float3 Position;
        public float3 Velocity;
        public float3 Gravity;
        public float Drag;
        public float MaxSpeed;

        public float Radius;
        public float TargetRadius;
        public float RadiusGrowthRate;
        public bool SyncTransformScale;

        public float MaxLifetime;
        public float MaxDistance;

        public int MaxBounces;
        public float Restitution;
        public float BounceDamping;
        public uint BounceLayerMask;

        public int MaxPierces;
        public float PierceSpeedRetention;
        public uint PierceLayerMask;

        public CollisionFilter CollisionFilter;
        public QueryInteraction QueryInteraction;

        public Entity Owner;
        public Entity SourceEntity;
        public Entity PayloadEntity;
        public float IgnoreOwnerDuration;
        public uint Faction;
        public int PayloadId;

        public bool OrientToVelocity;

        public static ProjectileDesc Bullet(
            float3 position,
            float3 velocity,
            float radius = 0f,
            float maxLifetime = 3f,
            CollisionFilter filter = default
        )
        {
            return new ProjectileDesc
            {
                Position = position,
                Velocity = velocity,
                Gravity = float3.zero,
                Drag = 0f,
                MaxSpeed = 0f,
                Radius = math.max(0f, radius),
                TargetRadius = math.max(0f, radius),
                RadiusGrowthRate = 0f,
                SyncTransformScale = false,
                MaxLifetime = math.max(0f, maxLifetime),
                MaxDistance = 0f,
                MaxBounces = 0,
                Restitution = 0.8f,
                BounceDamping = 0f,
                BounceLayerMask = 0u,
                MaxPierces = 0,
                PierceSpeedRetention = 1f,
                PierceLayerMask = 0u,
                CollisionFilter = IsEmptyFilter(filter) ? CollisionFilter.Default : filter,
                QueryInteraction = QueryInteraction.Default,
                Owner = Entity.Null,
                SourceEntity = Entity.Null,
                PayloadEntity = Entity.Null,
                IgnoreOwnerDuration = 0.1f,
                Faction = 0u,
                PayloadId = 0,
                OrientToVelocity = true,
            };
        }

        public static ProjectileDesc Grenade(
            float3 position,
            float3 velocity,
            float3 gravity,
            float radius = 0.15f,
            float fuseSeconds = 2.5f,
            CollisionFilter filter = default
        )
        {
            return new ProjectileDesc
            {
                Position = position,
                Velocity = velocity,
                Gravity = gravity,
                Drag = 0.05f,
                MaxSpeed = 0f,
                Radius = math.max(0f, radius),
                TargetRadius = math.max(0f, radius),
                RadiusGrowthRate = 0f,
                SyncTransformScale = false,
                MaxLifetime = math.max(0f, fuseSeconds),
                MaxDistance = 0f,
                MaxBounces = 6,
                Restitution = 0.45f,
                BounceDamping = 0.25f,
                BounceLayerMask = ~0u,
                MaxPierces = 0,
                PierceSpeedRetention = 1f,
                PierceLayerMask = 0u,
                CollisionFilter = IsEmptyFilter(filter) ? CollisionFilter.Default : filter,
                QueryInteraction = QueryInteraction.Default,
                Owner = Entity.Null,
                SourceEntity = Entity.Null,
                PayloadEntity = Entity.Null,
                IgnoreOwnerDuration = 0.15f,
                Faction = 0u,
                PayloadId = 0,
                OrientToVelocity = false,
            };
        }

        public static ProjectileDesc HomingMissile(
            float3 position,
            float3 initialVelocity,
            float maxSpeed = 32f,
            float radius = 0.2f,
            float maxLifetime = 6f,
            CollisionFilter filter = default
        )
        {
            return new ProjectileDesc
            {
                Position = position,
                Velocity = initialVelocity,
                Gravity = float3.zero,
                Drag = 0f,
                MaxSpeed = math.max(0f, maxSpeed),
                Radius = math.max(0f, radius),
                TargetRadius = math.max(0f, radius),
                RadiusGrowthRate = 0f,
                SyncTransformScale = false,
                MaxLifetime = math.max(0f, maxLifetime),
                MaxDistance = 0f,
                MaxBounces = 0,
                Restitution = 0.5f,
                BounceDamping = 0f,
                BounceLayerMask = 0u,
                MaxPierces = 0,
                PierceSpeedRetention = 1f,
                PierceLayerMask = 0u,
                CollisionFilter = IsEmptyFilter(filter) ? CollisionFilter.Default : filter,
                QueryInteraction = QueryInteraction.Default,
                Owner = Entity.Null,
                SourceEntity = Entity.Null,
                PayloadEntity = Entity.Null,
                IgnoreOwnerDuration = 0.15f,
                Faction = 0u,
                PayloadId = 0,
                OrientToVelocity = true,
            };
        }

        internal static bool IsEmptyFilter(in CollisionFilter filter)
        {
            return filter.BelongsTo == 0u && filter.CollidesWith == 0u && filter.GroupIndex == 0;
        }
    }

    public struct ProjectileHomingDesc
    {
        public Entity TargetEntity;
        public float3 TargetPosition;
        public float TurnRateRadians;
        public float ActivationDelay;
        public float MaxLockAngleRadians;
        public HomingLostBehavior LoseTargetBehavior;
    }

    public struct ProjectileDetonationDesc
    {
        public DetonationTrigger Trigger;
        public float Radius;
        public CollisionFilter Filter;
        public bool RequireLineOfSight;
        public CollisionFilter LineOfSightFilter;
    }
}
