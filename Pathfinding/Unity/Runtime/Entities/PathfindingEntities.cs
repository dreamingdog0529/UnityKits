#if UNITYKITS_PATHFINDING_ENTITIES
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
#if UNITYKITS_PATHFINDING_PHYSICS
using Unity.Physics;
#endif

namespace UnityKits.Pathfinding.Entities
{
    public struct NavigationVolumeBlob
    {
        public float VoxelSize;
        public float3 Origin;
        public int3 MinChunk;
        public int3 MaxChunk;
        public BlobArray<uint> StaticCells;
    }

    public struct NavigationVolumeSingleton : IComponentData
    {
        public BlobAssetReference<NavigationVolumeBlob> VolumeBlob;
        public UnityObjectRef<NavigationVolumeAsset> SourceAsset;
    }

    public struct PathAgent : IComponentData
    {
        public AgentProfile Profile;
    }

    public struct PathRequest : IComponentData
    {
        public float3 Start;
        public float3 Goal;
        public byte Pending;
    }

    public struct PathState : IComponentData
    {
        public PathStatus Status;
        public uint WorldVersion;
    }

    [InternalBufferCapacity(16)]
    public struct PathWaypointElement : IBufferElementData
    {
        public PathWaypoint Value;
    }

    public sealed class NavigationVolumeAuthoring : MonoBehaviour
    {
        public NavigationVolumeAsset VolumeAsset;
    }

    public sealed class NavigationVolumeBaker : Baker<NavigationVolumeAuthoring>
    {
        public override void Bake(NavigationVolumeAuthoring authoring)
        {
            if (authoring.VolumeAsset == null)
            {
                return;
            }

            var entity = GetEntity(TransformUsageFlags.None);
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<NavigationVolumeBlob>();
            root.VoxelSize = authoring.VolumeAsset.VoxelSize;
            root.Origin = authoring.VolumeAsset.Origin;
            root.MinChunk = authoring.VolumeAsset.MinChunk;
            root.MaxChunk = authoring.VolumeAsset.MaxChunk;
            builder.Allocate(ref root.StaticCells, 0);

            var blobRef = builder.CreateBlobAssetReference<NavigationVolumeBlob>(Allocator.Persistent);
            AddBlobAsset(ref blobRef, out _);

            AddComponent(
                entity,
                new NavigationVolumeSingleton { VolumeBlob = blobRef, SourceAsset = authoring.VolumeAsset }
            );
        }
    }

    [BurstCompile]
    public partial struct PathfindingStateSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<NavigationVolumeSingleton>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
#if UNITYKITS_PATHFINDING_PHYSICS
            var hasPhysics = SystemAPI.TryGetSingleton<PhysicsWorldSingleton>(out _);
            if (!hasPhysics)
            {
                return;
            }
#endif
            foreach (var (request, pathState) in SystemAPI.Query<RefRW<PathRequest>, RefRW<PathState>>())
            {
                if (request.ValueRO.Pending != 0)
                {
                    pathState.ValueRW.Status = PathStatus.Pending;
                }
            }
        }
    }
}
#endif
