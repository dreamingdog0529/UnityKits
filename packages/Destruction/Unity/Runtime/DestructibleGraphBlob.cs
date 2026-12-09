using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Destruction
{
    public struct ChunkNode
    {
        public float3 LocalPosition;
        public quaternion LocalRotation;
        public float3 HalfExtents;
        public float Mass;
        public float StrainThreshold;
        public byte IsAnchor;
    }

    public struct ChunkEdge
    {
        public int ChunkA;
        public int ChunkB;
        public float ConnectionStrength;
    }

    public struct DestructibleGraphBlob
    {
        public BlobArray<ChunkNode> Nodes;
        public BlobArray<ChunkEdge> Edges;
    }

    public struct ChunkBuildInput
    {
        public float3 LocalPosition;
        public quaternion LocalRotation;
        public float3 HalfExtents;
        public float Mass;
        public float StrainThreshold;
        public bool IsAnchor;
        public BlobAssetReference<Collider> CustomCollider;
    }

    public static class DestructibleGraphBuilder
    {
        public static BlobAssetReference<DestructibleGraphBlob> Build(
            NativeArray<ChunkBuildInput> chunks,
            float proximityTolerance,
            float defaultConnectionStrength,
            Allocator allocator
        )
        {
            var tolerance = math.max(0f, proximityTolerance);
            var toleranceSq = tolerance * tolerance;
            var count = chunks.Length;

            var boundsMin = new NativeArray<float3>(count, Allocator.Temp);
            var boundsMax = new NativeArray<float3>(count, Allocator.Temp);
            var edges = new NativeList<ChunkEdge>(math.max(count * 3, 1), Allocator.Temp);

            try
            {
                for (var i = 0; i < count; i++)
                {
                    var chunk = chunks[i];
                    var clampedExtents = math.max(
                        new float3(DestructionConstants.MinColliderExtent),
                        chunk.HalfExtents
                    );
                    var rot = new float3x3(math.normalizesafe(chunk.LocalRotation));
                    var rotatedExtents =
                        math.abs(rot.c0) * clampedExtents.x
                        + math.abs(rot.c1) * clampedExtents.y
                        + math.abs(rot.c2) * clampedExtents.z;
                    boundsMin[i] = chunk.LocalPosition - rotatedExtents;
                    boundsMax[i] = chunk.LocalPosition + rotatedExtents;
                }

                for (var i = 0; i < count; i++)
                {
                    var minA = boundsMin[i];
                    var maxA = boundsMax[i];
                    var thresholdA = math.max(DestructionConstants.MinStrainThreshold, chunks[i].StrainThreshold);

                    for (var j = i + 1; j < count; j++)
                    {
                        var distSq = ComputeAabbDistanceSq(minA, maxA, boundsMin[j], boundsMax[j]);
                        if (distSq > toleranceSq)
                        {
                            continue;
                        }

                        var thresholdB = math.max(DestructionConstants.MinStrainThreshold, chunks[j].StrainThreshold);
                        var strength =
                            defaultConnectionStrength > 0f
                                ? defaultConnectionStrength
                                : math.min(thresholdA, thresholdB);

                        edges.Add(
                            new ChunkEdge
                            {
                                ChunkA = i,
                                ChunkB = j,
                                ConnectionStrength = math.max(DestructionConstants.MinStrainThreshold, strength),
                            }
                        );
                    }
                }

                using var builder = new BlobBuilder(Allocator.Temp);
                ref var root = ref builder.ConstructRoot<DestructibleGraphBlob>();

                var nodeArray = builder.Allocate(ref root.Nodes, count);
                for (var i = 0; i < count; i++)
                {
                    var chunk = chunks[i];
                    nodeArray[i] = new ChunkNode
                    {
                        LocalPosition = chunk.LocalPosition,
                        LocalRotation = math.normalizesafe(chunk.LocalRotation),
                        HalfExtents = math.max(new float3(DestructionConstants.MinColliderExtent), chunk.HalfExtents),
                        Mass = math.max(DestructionConstants.MinMass, chunk.Mass),
                        StrainThreshold = math.max(DestructionConstants.MinStrainThreshold, chunk.StrainThreshold),
                        IsAnchor = chunk.IsAnchor ? (byte)1 : (byte)0,
                    };
                }

                var edgeArray = builder.Allocate(ref root.Edges, edges.Length);
                for (var i = 0; i < edges.Length; i++)
                {
                    edgeArray[i] = edges[i];
                }

                return builder.CreateBlobAssetReference<DestructibleGraphBlob>(allocator);
            }
            finally
            {
                boundsMin.Dispose();
                boundsMax.Dispose();
                edges.Dispose();
            }
        }

        public static float ComputeAabbDistanceSq(float3 minA, float3 maxA, float3 minB, float3 maxB)
        {
            var delta = math.max(float3.zero, math.max(minA - maxB, minB - maxA));
            return math.lengthsq(delta);
        }

        public static float3 ComputeInsetHalfExtents(float3 halfExtents)
        {
            var minExtent = new float3(DestructionConstants.MinColliderExtent);
            var finiteExtents = math.select(minExtent, halfExtents, math.isfinite(halfExtents));
            var clamped = math.max(minExtent, finiteExtents);
            var inset = math.min(
                new float3(DestructionConstants.ChunkColliderInset),
                clamped * DestructionConstants.MaxChunkColliderInsetRatio
            );
            return math.max(minExtent, clamped - inset);
        }

        public static BlobAssetReference<Collider> CreateChunkBoxCollider(
            float3 halfExtents,
            CollisionFilter filter,
            Material material
        )
        {
            var size = math.max(new float3(DestructionConstants.MinColliderExtent), halfExtents) * 2f;
            return BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = size,
                    BevelRadius = 0f,
                },
                filter,
                material
            );
        }

        public static BlobAssetReference<Collider> CreateChunkConvexCollider(
            NativeArray<float3> vertices,
            CollisionFilter filter,
            Material material
        )
        {
            if (!vertices.IsCreated || vertices.Length < DestructionConstants.MinConvexHullVertexCount)
            {
                return default;
            }

            for (var i = 0; i < vertices.Length; i++)
            {
                if (!math.all(math.isfinite(vertices[i])))
                {
                    return default;
                }
            }

            return ConvexCollider.Create(vertices, ConvexHullGenerationParameters.Default, filter, material);
        }

        public static Material CreateCollisionEventMaterial()
        {
            var material = Material.Default;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;
            return material;
        }
    }
}
