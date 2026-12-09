using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;

namespace UnityKits.Destruction
{
    public enum ChunkState : byte
    {
        Attached = 0,
        PendingDetach = 1,
        Detached = 2,
    }

    public enum DestructionFieldShape : byte
    {
        Sphere = 0,
        Box = 1,
    }

    public enum DebrisRestBehavior : byte
    {
        MakeStatic = 0,
        Destroy = 1,
    }

    public enum ChunkColliderShape : byte
    {
        Box = 0,
        ConvexMesh = 1,
    }

    public struct DestructibleCluster : IComponentData
    {
        public BlobAssetReference<DestructibleGraphBlob> Graph;
        public float InitialTotalMass;
        public float RemainingMass;
        public float CollisionDamageScale;
        public float MinimumCollisionImpulse;
        public float DebrisMaxLifetime;
        public float DebrisSleepSpeedThreshold;
        public float DebrisSleepAngularSpeedThreshold;
        public float DebrisSleepDuration;
        public DebrisRestBehavior DebrisRestBehavior;
        public byte IsDirty;
        public byte IsStaticCluster;
        public byte IgnoreAnchors;
    }

    internal struct RuntimeColliderCleanup : ICleanupComponentData
    {
        public BlobAssetReference<Collider> Collider;
    }

    public struct ClusterChunkElement : IBufferElementData
    {
        public Entity ChunkEntity;
        public BlobAssetReference<Collider> ChunkCollider;
        public float AccumulatedStrain;
        public float3 AccumulatedLinearImpulse;
        public float3 AccumulatedAngularImpulse;
        public ChunkState State;
        public int DetachmentGroupId;
    }

    public struct ActiveEdgeElement : IBufferElementData
    {
        public byte IsActive;
    }

    public struct ChunkTag : IComponentData
    {
        public Entity ClusterEntity;
        public int ChunkIndex;
    }

    public struct DestructionFieldRequest : IComponentData
    {
        public DestructionFieldShape Shape;
        public float3 Center;
        public quaternion Rotation;
        public float3 HalfExtents;
        public float Radius;
        public float StrainAmount;
        public float ImpulseStrength;
        public float FalloffExponent;

        public static DestructionFieldRequest CreateSphere(
            float3 center,
            float radius,
            float strainAmount,
            float impulseStrength = 0f,
            float falloffExponent = 1f
        )
        {
            return new DestructionFieldRequest
            {
                Shape = DestructionFieldShape.Sphere,
                Center = center,
                Rotation = quaternion.identity,
                HalfExtents = float3.zero,
                Radius = math.max(DestructionConstants.MinRadius, radius),
                StrainAmount = math.max(0f, strainAmount),
                ImpulseStrength = math.max(0f, impulseStrength),
                FalloffExponent = math.max(0f, falloffExponent),
            };
        }

        public static DestructionFieldRequest CreateBox(
            float3 center,
            quaternion rotation,
            float3 halfExtents,
            float strainAmount,
            float impulseStrength = 0f,
            float falloffExponent = 1f
        )
        {
            return new DestructionFieldRequest
            {
                Shape = DestructionFieldShape.Box,
                Center = center,
                Rotation = math.normalizesafe(rotation),
                HalfExtents = math.max(new float3(DestructionConstants.MinColliderExtent), halfExtents),
                Radius = 0f,
                StrainAmount = math.max(0f, strainAmount),
                ImpulseStrength = math.max(0f, impulseStrength),
                FalloffExponent = math.max(0f, falloffExponent),
            };
        }
    }

    public struct DebrisLifetime : IComponentData
    {
        public float ElapsedTime;
        public float MaxLifetime;
        public float LowSpeedElapsed;
        public float SleepSpeedThreshold;
        public float SleepAngularSpeedThreshold;
        public float SleepDuration;
        public DebrisRestBehavior RestBehavior;
        public byte IsSettled;
    }

    [UpdateInGroup(typeof(AfterPhysicsSystemGroup))]
    public partial class DestructionSystemGroup : ComponentSystemGroup { }
}
