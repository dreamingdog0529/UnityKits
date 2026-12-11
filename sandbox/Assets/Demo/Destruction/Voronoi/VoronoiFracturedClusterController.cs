using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityKits.Destruction;
using Collider = Unity.Physics.Collider;
using Material = UnityEngine.Material;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal sealed class VoronoiFracturedClusterController
    {
        private RuntimeClusterHandle _clusterHandle;
        private readonly List<BlobAssetReference<Collider>> _ownedCustomColliders =
            new List<BlobAssetReference<Collider>>();
        private readonly List<Entity> _spawnedChunkEntities = new List<Entity>();

        internal Entity ClusterEntity => _clusterHandle != null ? _clusterHandle.ClusterEntity : Entity.Null;
        internal int ActiveClusterCount { get; private set; }
        internal int SubClusterCount { get; private set; }
        internal int ActiveChunkCount { get; private set; }
        internal int DetachedChunkCount { get; private set; }
        internal IReadOnlyList<Entity> SpawnedChunkEntities => _spawnedChunkEntities;

        internal void SpawnCluster(
            DestructionDemoEnvironment environment,
            FracturedMeshAsset fractureAsset,
            IReadOnlyList<int> validChunkIndices,
            LocalTransform buildingTransform,
            float proximityTolerance,
            Material material,
            RenderMeshDescription renderMeshDescription,
            IReadOnlyList<float> priorAccumulatedStrain,
            IReadOnlyList<float3> priorAccumulatedImpulse
        )
        {
            if (fractureAsset == null || !environment.IsReady)
            {
                return;
            }

            var chunkCount = validChunkIndices.Count;
            if (chunkCount == 0)
            {
                return;
            }

            var entityManager = environment.EntityManager;
            var sourceChunks = fractureAsset.Chunks;
            var chunkMeshes = new Mesh[chunkCount];
            var inputs = new NativeArray<ChunkBuildInput>(chunkCount, Allocator.Temp);
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();

            try
            {
                for (var i = 0; i < chunkCount; i++)
                {
                    var data = sourceChunks[validChunkIndices[i]];
                    chunkMeshes[i] = data.Mesh;
                    var customCollider = TryCreateChunkConvexCollider(data.ColliderVertices, physicsMaterial);
                    if (customCollider.IsCreated)
                    {
                        _ownedCustomColliders.Add(customCollider);
                    }

                    inputs[i] = new ChunkBuildInput
                    {
                        LocalPosition = data.LocalPosition,
                        LocalRotation = quaternion.identity,
                        HalfExtents = data.HalfExtents,
                        Mass = data.Mass,
                        StrainThreshold = data.StrainThreshold,
                        IsAnchor = data.IsAnchor,
                        CustomCollider = customCollider,
                    };
                }

                var settings = ClusterCreationSettings.Default;
                settings.WorldPosition = buildingTransform.Position;
                settings.WorldRotation = buildingTransform.Rotation;
                settings.IsStaticCluster = true;
                settings.ProximityTolerance = Mathf.Max(0f, proximityTolerance);
                // 0 指定で DestructibleGraphBuilder が各破片の StrainThreshold 最小値をボンド強度へ反映
                settings.DefaultConnectionStrength = 0f;
                settings.CollisionDamageScale = DestructionDemoConstants.CollisionDamageScale;
                settings.MinimumCollisionImpulse = DestructionDemoConstants.MinimumCollisionImpulse;
                settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

                _clusterHandle = DestructionFactory.CreateCluster(entityManager, inputs, settings);

                // RenderMeshArray は IRefCounted な RenderMeshArrayHost を内部保持し、
                // 全チャンク破棄時にホストが解放されるためクラスタ生成ごとに新規作成する
                var chunkBuffer = entityManager.GetBuffer<ClusterChunkElement>(_clusterHandle.ClusterEntity);
                var chunkEntities = new NativeArray<Entity>(chunkBuffer.Length, Allocator.Temp);
                var hasPriorDamage = false;

                try
                {
                    // 先に全チャンク Entity を追跡リストへ登録し、途中例外時のチャンク残留と Use-After-Free を防止
                    for (var i = 0; i < chunkBuffer.Length; i++)
                    {
                        var element = chunkBuffer[i];
                        var modified = false;

                        if (
                            priorAccumulatedStrain != null
                            && i < priorAccumulatedStrain.Count
                            && priorAccumulatedStrain[i] > 0f
                        )
                        {
                            element.AccumulatedStrain = priorAccumulatedStrain[i];
                            modified = true;
                        }

                        if (
                            priorAccumulatedImpulse != null
                            && i < priorAccumulatedImpulse.Count
                            && math.lengthsq(priorAccumulatedImpulse[i]) > 0f
                        )
                        {
                            element.AccumulatedLinearImpulse = priorAccumulatedImpulse[i];
                            modified = true;
                        }

                        if (modified)
                        {
                            chunkBuffer[i] = element;
                            hasPriorDamage = true;
                        }

                        chunkEntities[i] = element.ChunkEntity;
                        _spawnedChunkEntities.Add(element.ChunkEntity);
                    }

                    if (hasPriorDamage)
                    {
                        var cluster = entityManager.GetComponentData<DestructibleCluster>(_clusterHandle.ClusterEntity);
                        cluster.IsDirty = 1;
                        entityManager.SetComponentData(_clusterHandle.ClusterEntity, cluster);
                    }

                    var renderMeshArray = new RenderMeshArray(new[] { material }, chunkMeshes);
                    for (var i = 0; i < chunkEntities.Length; i++)
                    {
                        var chunkEntity = chunkEntities[i];
                        RenderMeshUtility.AddComponents(
                            chunkEntity,
                            entityManager,
                            renderMeshDescription,
                            renderMeshArray,
                            MaterialMeshInfo.FromRenderMeshArrayIndices(0, i)
                        );
                    }
                }
                finally
                {
                    chunkEntities.Dispose();
                }
            }
            catch
            {
                DestroyClusterEntities(environment, deferDisposal: false);
                throw;
            }
            finally
            {
                inputs.Dispose();
            }

            UpdateStats(environment);
        }

        internal void UpdateStats(DestructionDemoEnvironment environment)
        {
            ActiveClusterCount = 0;
            SubClusterCount = 0;
            ActiveChunkCount = 0;
            DetachedChunkCount = 0;

            if (!environment.IsReady)
            {
                return;
            }

            environment.CountClusters(out var activeClusters, out var subClusters);
            ActiveClusterCount = activeClusters;
            SubClusterCount = subClusters;

            var entityManager = environment.EntityManager;
            var primaryCluster = ClusterEntity;
            for (var i = _spawnedChunkEntities.Count - 1; i >= 0; i--)
            {
                var chunkEntity = _spawnedChunkEntities[i];
                if (!entityManager.Exists(chunkEntity))
                {
                    _spawnedChunkEntities.RemoveAt(i);
                    continue;
                }

                ActiveChunkCount++;
                if (!entityManager.HasComponent<Parent>(chunkEntity))
                {
                    DetachedChunkCount++;
                }
                else if (primaryCluster != Entity.Null)
                {
                    var parent = entityManager.GetComponentData<Parent>(chunkEntity).Value;
                    if (parent != primaryCluster)
                    {
                        DetachedChunkCount++;
                    }
                }
            }
        }

        internal void DestroyClusterEntities(DestructionDemoEnvironment environment, bool deferDisposal)
        {
            if (environment.IsReady)
            {
                environment.CompleteAllTrackedJobs();
                environment.DestroyClusterAndRequestEntities();

                var entityManager = environment.EntityManager;
                for (var i = 0; i < _spawnedChunkEntities.Count; i++)
                {
                    var entity = _spawnedChunkEntities[i];
                    if (entityManager.Exists(entity))
                    {
                        entityManager.DestroyEntity(entity);
                    }
                }
            }

            _spawnedChunkEntities.Clear();

            var collidersToRelease =
                _ownedCustomColliders.Count > 0 ? new List<BlobAssetReference<Collider>>(_ownedCustomColliders) : null;
            _ownedCustomColliders.Clear();

            if (_clusterHandle != null || collidersToRelease != null)
            {
                if (deferDisposal && environment.IsReady)
                {
                    environment.EnqueueDeferredDisposal(_clusterHandle, collidersToRelease);
                }
                else
                {
                    _clusterHandle?.Dispose();
                    if (collidersToRelease != null)
                    {
                        DestructionDemoEnvironment.DisposeColliderList(collidersToRelease);
                    }
                }

                _clusterHandle = null;
            }
        }

        private static BlobAssetReference<Collider> TryCreateChunkConvexCollider(
            Vector3[] colliderVertices,
            Unity.Physics.Material physicsMaterial
        )
        {
            if (colliderVertices == null || colliderVertices.Length < DestructionConstants.MinConvexHullVertexCount)
            {
                return default;
            }

            var nativeVerts = new NativeArray<float3>(colliderVertices.Length, Allocator.Temp);
            try
            {
                for (var v = 0; v < colliderVertices.Length; v++)
                {
                    nativeVerts[v] = colliderVertices[v];
                }

                return DestructibleGraphBuilder.CreateChunkConvexCollider(
                    nativeVerts,
                    CollisionFilter.Default,
                    physicsMaterial
                );
            }
            catch (ArgumentException)
            {
                // 共面または縮退した薄片セルは BoxCollider フォールバックへ委譲
                return default;
            }
            finally
            {
                nativeVerts.Dispose();
            }
        }
    }
}
