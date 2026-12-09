using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using Collider = Unity.Physics.Collider;
using Material = Unity.Physics.Material;

namespace UnityKits.Destruction
{
    public sealed class DestructibleAuthoring : MonoBehaviour
    {
        public bool IsStaticCluster = true;
        public ChunkColliderShape ColliderShape = ChunkColliderShape.Box;
        public float ProximityTolerance = DestructionConstants.DefaultProximityTolerance;
        public float DefaultConnectionStrength = DestructionConstants.DefaultConnectionStrength;
        public float CollisionDamageScale = DestructionConstants.DefaultCollisionDamageScale;
        public float MinimumCollisionImpulse = DestructionConstants.DefaultMinimumCollisionImpulse;
        public float DebrisMaxLifetime = DestructionConstants.DefaultDebrisMaxLifetime;
        public float DebrisSleepSpeedThreshold = DestructionConstants.DefaultDebrisSleepSpeedThreshold;
        public float DebrisSleepAngularSpeedThreshold = DestructionConstants.DefaultDebrisSleepAngularSpeedThreshold;
        public float DebrisSleepDuration = DestructionConstants.DefaultDebrisSleepDuration;
        public DebrisRestBehavior DebrisRestBehavior = DebrisRestBehavior.MakeStatic;
    }

    public sealed class DestructibleBaker : Baker<DestructibleAuthoring>
    {
        public override void Bake(DestructibleAuthoring authoring)
        {
            var chunkComponents = new List<DestructibleChunkAuthoring>();
            GetComponentsInChildren(chunkComponents);
            var validChunks = new List<DestructibleChunkAuthoring>(chunkComponents.Count);
            for (var i = 0; i < chunkComponents.Count; i++)
            {
                if (chunkComponents[i].gameObject != authoring.gameObject)
                {
                    validChunks.Add(chunkComponents[i]);
                }
            }

            if (validChunks.Count == 0)
            {
                return;
            }

            var parentTransform = authoring.transform;
            var parentFlags = authoring.IsStaticCluster ? TransformUsageFlags.Renderable : TransformUsageFlags.Dynamic;
            var clusterEntity = GetEntity(parentFlags);

            var inputs = new NativeArray<ChunkBuildInput>(validChunks.Count, Allocator.Temp);
            var compoundChildren = new NativeArray<CompoundCollider.ColliderBlobInstance>(
                validChunks.Count,
                Allocator.Temp
            );

            try
            {
                var filter = CollisionFilter.Default;
                var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
                var totalMass = 0f;

                var chunkBuffer = AddBuffer<ClusterChunkElement>(clusterEntity);
                chunkBuffer.ResizeUninitialized(validChunks.Count);

                for (var i = 0; i < validChunks.Count; i++)
                {
                    var chunkAuthoring = validChunks[i];
                    var chunkTransform = chunkAuthoring.transform;
                    var localPos = (float3)parentTransform.InverseTransformPoint(chunkTransform.position);
                    var localRot = math.mul(
                        math.inverse((quaternion)parentTransform.rotation),
                        (quaternion)chunkTransform.rotation
                    );
                    var halfExtents = ResolveHalfExtents(chunkAuthoring);
                    var mass = math.max(DestructionConstants.MinMass, chunkAuthoring.Mass);
                    totalMass += mass;

                    inputs[i] = new ChunkBuildInput
                    {
                        LocalPosition = localPos,
                        LocalRotation = math.normalizesafe(localRot),
                        HalfExtents = halfExtents,
                        Mass = mass,
                        StrainThreshold = math.max(
                            DestructionConstants.MinStrainThreshold,
                            chunkAuthoring.StrainThreshold
                        ),
                        IsAnchor = chunkAuthoring.IsAnchor,
                    };

                    var chunkEntity = GetEntity(chunkAuthoring.gameObject, TransformUsageFlags.Dynamic);
                    AddComponent(chunkEntity, new ChunkTag { ClusterEntity = clusterEntity, ChunkIndex = i });

                    var chunkCollider = CreateChunkCollider(
                        chunkAuthoring,
                        authoring.ColliderShape,
                        halfExtents,
                        filter,
                        material
                    );
                    AddBlobAsset(ref chunkCollider, out _);

                    compoundChildren[i] = new CompoundCollider.ColliderBlobInstance
                    {
                        Collider = chunkCollider,
                        CompoundFromChild = new RigidTransform(inputs[i].LocalRotation, inputs[i].LocalPosition),
                        Entity = chunkEntity,
                    };

                    chunkBuffer[i] = new ClusterChunkElement
                    {
                        ChunkEntity = chunkEntity,
                        ChunkCollider = chunkCollider,
                        AccumulatedStrain = 0f,
                        AccumulatedLinearImpulse = float3.zero,
                        AccumulatedAngularImpulse = float3.zero,
                        State = ChunkState.Attached,
                        DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId,
                    };
                }

                var graphBlob = DestructibleGraphBuilder.Build(
                    inputs,
                    authoring.ProximityTolerance,
                    authoring.DefaultConnectionStrength,
                    Allocator.Persistent
                );
                AddBlobAsset(ref graphBlob, out _);

                var edgeCount = graphBlob.Value.Edges.Length;
                var edgeBuffer = AddBuffer<ActiveEdgeElement>(clusterEntity);
                edgeBuffer.ResizeUninitialized(edgeCount);
                for (var i = 0; i < edgeCount; i++)
                {
                    edgeBuffer[i] = new ActiveEdgeElement { IsActive = 1 };
                }

                var compoundCollider = CompoundCollider.Create(compoundChildren);
                AddBlobAsset(ref compoundCollider, out _);

                AddComponent(
                    clusterEntity,
                    new DestructibleCluster
                    {
                        Graph = graphBlob,
                        InitialTotalMass = totalMass,
                        RemainingMass = totalMass,
                        CollisionDamageScale = math.max(0f, authoring.CollisionDamageScale),
                        MinimumCollisionImpulse = math.max(0f, authoring.MinimumCollisionImpulse),
                        DebrisMaxLifetime = math.max(0f, authoring.DebrisMaxLifetime),
                        DebrisSleepSpeedThreshold = math.max(0f, authoring.DebrisSleepSpeedThreshold),
                        DebrisSleepAngularSpeedThreshold = math.max(0f, authoring.DebrisSleepAngularSpeedThreshold),
                        DebrisSleepDuration = math.max(0f, authoring.DebrisSleepDuration),
                        DebrisRestBehavior = authoring.DebrisRestBehavior,
                        IsDirty = 0,
                        IsStaticCluster = authoring.IsStaticCluster ? (byte)1 : (byte)0,
                        IgnoreAnchors = 0,
                    }
                );

                AddComponent(clusterEntity, new PhysicsCollider { Value = compoundCollider });
                AddSharedComponent(clusterEntity, new PhysicsWorldIndex());

                if (!authoring.IsStaticCluster)
                {
                    unsafe
                    {
                        AddComponent(
                            clusterEntity,
                            PhysicsMass.CreateDynamic(compoundCollider.Value.MassProperties, totalMass)
                        );
                    }
                    AddComponent(clusterEntity, new PhysicsVelocity());
                }
            }
            finally
            {
                inputs.Dispose();
                compoundChildren.Dispose();
            }
        }

        private static BlobAssetReference<Collider> CreateChunkCollider(
            DestructibleChunkAuthoring chunkAuthoring,
            ChunkColliderShape colliderShape,
            float3 halfExtents,
            CollisionFilter filter,
            Material material
        )
        {
            if (
                colliderShape == ChunkColliderShape.ConvexMesh
                && chunkAuthoring.TryGetComponent<MeshFilter>(out var meshFilter)
                && meshFilter.sharedMesh != null
            )
            {
                var meshVertices = meshFilter.sharedMesh.vertices;
                if (meshVertices != null && meshVertices.Length >= DestructionConstants.MinConvexHullVertexCount)
                {
                    var localScale = (float3)chunkAuthoring.transform.localScale;
                    var scaledVertices = new NativeArray<float3>(meshVertices.Length, Allocator.Temp);
                    try
                    {
                        for (var v = 0; v < meshVertices.Length; v++)
                        {
                            scaledVertices[v] = (float3)meshVertices[v] * localScale;
                        }

                        var convexCollider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                            scaledVertices,
                            filter,
                            material
                        );
                        if (convexCollider.IsCreated)
                        {
                            return convexCollider;
                        }
                    }
                    finally
                    {
                        scaledVertices.Dispose();
                    }
                }
            }

            return DestructibleGraphBuilder.CreateChunkBoxCollider(
                DestructibleGraphBuilder.ComputeInsetHalfExtents(halfExtents),
                filter,
                material
            );
        }

        private static float3 ResolveHalfExtents(DestructibleChunkAuthoring chunkAuthoring)
        {
            var overrideExtents = (float3)chunkAuthoring.OverrideHalfExtents;
            if (math.any(overrideExtents > float3.zero))
            {
                return math.max(new float3(DestructionConstants.MinColliderExtent), overrideExtents);
            }

            if (chunkAuthoring.TryGetComponent<MeshFilter>(out var meshFilter) && meshFilter.sharedMesh != null)
            {
                var localScale = math.abs((float3)chunkAuthoring.transform.localScale);
                return math.max(
                    new float3(DestructionConstants.MinColliderExtent),
                    (float3)meshFilter.sharedMesh.bounds.extents * localScale
                );
            }

            return new float3(DestructionConstants.DefaultChunkHalfExtent);
        }
    }
}
