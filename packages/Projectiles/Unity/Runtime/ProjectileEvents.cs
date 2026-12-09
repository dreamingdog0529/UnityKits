using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Projectiles
{
    public struct ProjectileEventSingleton : IComponentData { }

    public struct ProjectileTimeScale : IComponentData
    {
        public float Scale;
        public byte Paused;

        public static ProjectileTimeScale Default => new ProjectileTimeScale { Scale = 1f, Paused = 0 };

        public readonly bool IsPaused => Paused != 0;
    }

    public enum ProjectileHitOutcome : byte
    {
        Impacted = 0,
        Bounced = 1,
        Pierced = 2,
        AreaEffect = 3,
    }

    public struct ProjectileHitEvent : IBufferElementData
    {
        public Entity ProjectileEntity;
        public Entity SourceEntity;
        public Entity PayloadEntity;
        public Entity Owner;
        public uint Faction;
        public int PayloadId;
        public Entity HitEntity;
        public ColliderKey ColliderKey;
        public float3 Position;
        public float3 Normal;
        public float3 IncomingVelocity;
        public float Distance;
        public ProjectileHitOutcome Outcome;
        public ushort BounceIndex;
        public ushort PierceIndex;
    }

    public struct ProjectileExpiredEvent : IBufferElementData
    {
        public Entity ProjectileEntity;
        public Entity SourceEntity;
        public Entity PayloadEntity;
        public Entity Owner;
        public uint Faction;
        public int PayloadId;
        public float3 Position;
        public float3 LastVelocity;
        public ProjectileExpireReason Reason;
    }

    public struct ProjectileBeamRequest : IBufferElementData
    {
        public float3 Origin;
        public float3 Direction;
        public float MaxDistance;
        public float Radius;
        public int MaxBounces;
        public int MaxPierces;
        public uint BounceLayerMask;
        public uint PierceLayerMask;
        public CollisionFilter CollisionFilter;
        public QueryInteraction QueryInteraction;
        public Entity Owner;
        public Entity SourceEntity;
        public Entity PayloadEntity;
        public uint Faction;
        public int PayloadId;
        public int RequestId;
    }

    public struct ProjectileBeamSegment : IBufferElementData
    {
        public int RequestId;
        public int SegmentIndex;
        public float3 Start;
        public float3 End;
        public byte DidHit;
        public float3 HitNormal;
    }
}
