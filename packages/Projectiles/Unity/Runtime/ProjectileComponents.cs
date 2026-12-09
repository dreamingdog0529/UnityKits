using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Projectiles
{
    public struct ProjectileTag : IComponentData { }

    public enum ProjectileExpireReason : byte
    {
        Impacted = 0,
        LifetimeExpired = 1,
        DistanceExpired = 2,
        Manual = 3,
    }

    public enum HomingLostBehavior : byte
    {
        ContinueStraight = 0,
        SeekLastPosition = 1,
    }

    public enum DetonationTrigger : byte
    {
        OnImpact = 0,
        OnExpire = 1,
        Both = 2,
    }

    public struct ProjectileMotion : IComponentData
    {
        public const byte FlagOrientToVelocity = 1 << 0;

        public float3 Velocity;
        public float3 Gravity;
        public float Drag;
        public float MaxSpeed;
        public byte Flags;

        public bool OrientToVelocity
        {
            readonly get => (Flags & FlagOrientToVelocity) != 0;
            set
            {
                if (value)
                {
                    Flags |= FlagOrientToVelocity;
                }
                else
                {
                    Flags = (byte)(Flags & ~FlagOrientToVelocity);
                }
            }
        }
    }

    public struct ProjectileShape : IComponentData
    {
        public float Radius;
        public float TargetRadius;
        public float RadiusGrowthRate;
        public float InitialRadius;
        public byte SyncTransformScale;
    }

    public struct ProjectileLifetime : IComponentData
    {
        public float ElapsedTime;
        public float MaxLifetime;
        public float TraveledDistance;
        public float MaxDistance;
    }

    public struct ProjectileCollision : IComponentData
    {
        public CollisionFilter Filter;
        public QueryInteraction QueryInteraction;
        public uint BounceLayerMask;
        public uint PierceLayerMask;
        public int RemainingBounces;
        public int RemainingPierces;
        public ushort BounceCount;
        public ushort PierceCount;
        public float Restitution;
        public float BounceDamping;
        public float PierceSpeedRetention;
    }

    public struct ProjectileMeta : IComponentData
    {
        public Entity Owner;
        public Entity SourceEntity;
        public Entity PayloadEntity;
        public float IgnoreOwnerRemainingTime;
        public uint Faction;
        public int PayloadId;
    }

    public struct ProjectileHoming : IComponentData, IEnableableComponent
    {
        public Entity TargetEntity;
        public float3 TargetPosition;
        public float TurnRateRadians;
        public float ActivationDelay;
        public float MaxLockAngleRadians;
        public HomingLostBehavior LoseTargetBehavior;
    }

    public struct ProjectileDetonation : IComponentData
    {
        public DetonationTrigger Trigger;
        public float Radius;
        public CollisionFilter Filter;
        public byte RequireLineOfSight;
        public CollisionFilter LineOfSightFilter;
    }

    [InternalBufferCapacity(4)]
    public struct ProjectileHitHistory : IBufferElementData
    {
        public Entity Entity;
    }

    public struct ProjectilePendingDestroy : IComponentData, IEnableableComponent
    {
        public ProjectileExpireReason Reason;
        public byte HasDetonationOrigin;
        public float3 DetonationOrigin;
    }
}
