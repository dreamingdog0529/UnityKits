using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityKits.Destruction;
using Collider = Unity.Physics.Collider;
using Material = UnityEngine.Material;
using PhysicsBoxCollider = Unity.Physics.BoxCollider;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal sealed class VoronoiIntactBuildingController
    {
        private const float OffsetEqualityEpsilonSq = 1e-8f;
        private const float MinBoundsExtentFactor = 2f;

        private Entity _intactProxyEntity;
        private BlobAssetReference<Collider> _intactProxyCollider;
        private GameObject _intactModelRoot;
        private GameObject _cachedSourceModel;
        private float _cachedUniformScale;
        private Vector3 _cachedNormalizationOffset;
        private Material _cachedMaterial;
        private readonly List<float> _accumulatedStrain = new List<float>();
        private readonly List<float3> _accumulatedImpulse = new List<float3>();
        private readonly List<float> _pendingStrainDeltas = new List<float>();
        private readonly List<float3> _pendingImpulseDeltas = new List<float3>();

        internal GameObject IntactModelRoot => _intactModelRoot;
        internal Entity IntactProxyEntity => _intactProxyEntity;
        internal IReadOnlyList<float> AccumulatedStrain => _accumulatedStrain;
        internal IReadOnlyList<float3> AccumulatedImpulse => _accumulatedImpulse;

        internal void SetupIntactState(
            DestructionDemoEnvironment environment,
            FracturedMeshAsset fractureAsset,
            Material material,
            Transform buildingTransform,
            LocalTransform buildingLocalTransform,
            int validChunkCount
        )
        {
            DestroyProxyEntity(environment, deferDisposal: true);
            ResetAccumulatedDamage(validChunkCount);
            EnsureIntactModelInstance(fractureAsset, material, buildingTransform);
            _intactModelRoot.transform.SetPositionAndRotation(buildingTransform.position, buildingTransform.rotation);
            _intactModelRoot.transform.localScale = Vector3.one;
            SetVisible(true);
            CreateProxyEntity(environment, fractureAsset, buildingLocalTransform);
        }

        internal void ResetAccumulatedDamage(int validChunkCount)
        {
            _accumulatedStrain.Clear();
            _accumulatedImpulse.Clear();
            for (var i = 0; i < validChunkCount; i++)
            {
                _accumulatedStrain.Add(0f);
                _accumulatedImpulse.Add(float3.zero);
            }
        }

        internal void SetVisible(bool visible)
        {
            if (_intactModelRoot != null && _intactModelRoot.activeSelf != visible)
            {
                _intactModelRoot.SetActive(visible);
            }
        }

        internal bool EvaluateSphereField(
            FracturedMeshAsset fractureAsset,
            IReadOnlyList<int> validChunkIndices,
            LocalTransform buildingTransform,
            in DestructionFieldRequest request,
            out bool willFracture
        )
        {
            willFracture = false;

            if (
                fractureAsset == null
                || validChunkIndices.Count == 0
                || !math.all(math.isfinite(request.Center))
                || !math.isfinite(request.Radius)
                || !math.isfinite(request.StrainAmount)
                || !math.isfinite(request.ImpulseStrength)
                || !math.isfinite(request.FalloffExponent)
            )
            {
                return false;
            }

            var strainAmount = math.max(0f, request.StrainAmount);
            var impulseStrength = math.max(0f, request.ImpulseStrength);
            if (strainAmount <= 0f && impulseStrength <= 0f)
            {
                return false;
            }

            var radius = math.max(DestructionConstants.MinRadius, request.Radius);
            var radiusSq = radius * radius;
            var sourceChunks = fractureAsset.Chunks;

            _pendingStrainDeltas.Clear();
            _pendingImpulseDeltas.Clear();
            var anyAffected = false;

            for (var i = 0; i < validChunkIndices.Count; i++)
            {
                var data = sourceChunks[validChunkIndices[i]];
                var chunkWorldPos = buildingTransform.TransformPoint(data.LocalPosition);
                var delta = chunkWorldPos - request.Center;
                var distSq = math.lengthsq(delta);

                var addedStrain = 0f;
                var addedImpulse = float3.zero;
                if (distSq <= radiusSq)
                {
                    var normalizedDistance = math.saturate(math.sqrt(distSq) / radius);
                    var falloff =
                        request.FalloffExponent <= 0f
                            ? 1f
                            : math.pow(math.saturate(1f - normalizedDistance), request.FalloffExponent);
                    if (falloff > 0f)
                    {
                        var direction =
                            distSq > DestructionConstants.DirectionEpsilonSq ? delta * math.rsqrt(distSq) : math.up();
                        addedStrain = strainAmount * falloff;
                        addedImpulse = direction * (impulseStrength * falloff);
                    }
                }

                _pendingStrainDeltas.Add(addedStrain);
                _pendingImpulseDeltas.Add(addedImpulse);
                if (addedStrain > 0f || math.lengthsq(addedImpulse) > 0f)
                {
                    anyAffected = true;
                }

                if (addedStrain > 0f)
                {
                    var threshold = math.max(data.StrainThreshold, DestructionConstants.MinStrainThreshold);
                    if (_accumulatedStrain[i] + addedStrain >= threshold)
                    {
                        willFracture = true;
                    }
                }
            }

            return anyAffected;
        }

        internal void CommitPendingDamage()
        {
            for (var i = 0; i < _pendingStrainDeltas.Count; i++)
            {
                _accumulatedStrain[i] += _pendingStrainDeltas[i];
                _accumulatedImpulse[i] += _pendingImpulseDeltas[i];
            }
        }

        internal void DestroyProxyEntity(DestructionDemoEnvironment environment, bool deferDisposal)
        {
            if (
                environment.IsReady
                && _intactProxyEntity != Entity.Null
                && environment.EntityManager.Exists(_intactProxyEntity)
            )
            {
                environment.CompleteAllTrackedJobs();
                environment.EntityManager.DestroyEntity(_intactProxyEntity);
            }

            _intactProxyEntity = Entity.Null;

            if (_intactProxyCollider.IsCreated)
            {
                if (deferDisposal && environment.IsReady)
                {
                    environment.EnqueueDeferredDisposal(_intactProxyCollider);
                }
                else
                {
                    _intactProxyCollider.Dispose();
                }

                _intactProxyCollider = default;
            }
        }

        internal void Dispose(DestructionDemoEnvironment environment)
        {
            DestroyProxyEntity(environment, deferDisposal: false);

            if (_intactModelRoot != null)
            {
                UnityEngine.Object.Destroy(_intactModelRoot);
                _intactModelRoot = null;
                _cachedSourceModel = null;
                _cachedMaterial = null;
            }
        }

        private void EnsureIntactModelInstance(
            FracturedMeshAsset fractureAsset,
            Material material,
            Transform buildingTransform
        )
        {
            if (
                _intactModelRoot != null
                && _cachedSourceModel == fractureAsset.SourceModel
                && Mathf.Approximately(_cachedUniformScale, fractureAsset.UniformScale)
                && (_cachedNormalizationOffset - fractureAsset.SourceNormalizationOffset).sqrMagnitude
                    < OffsetEqualityEpsilonSq
                && _cachedMaterial == material
            )
            {
                return;
            }

            if (_intactModelRoot != null)
            {
                UnityEngine.Object.Destroy(_intactModelRoot);
                _intactModelRoot = null;
            }

            // 親オブジェクトの非単位スケール影響を避けるためルート直下へ配置し位置と回転のみ同期
            _intactModelRoot = new GameObject("IntactBuildingRoot");
            var rootTransform = _intactModelRoot.transform;
            rootTransform.SetPositionAndRotation(buildingTransform.position, buildingTransform.rotation);
            rootTransform.localScale = Vector3.one;

            var modelInstance = UnityEngine.Object.Instantiate(
                fractureAsset.SourceModel,
                rootTransform,
                worldPositionStays: false
            );
            modelInstance.name = fractureAsset.SourceModel.name;
            var modelTransform = modelInstance.transform;
            modelTransform.SetLocalPositionAndRotation(fractureAsset.SourceNormalizationOffset, Quaternion.identity);
            modelTransform.localScale = Vector3.one * fractureAsset.UniformScale;

            var renderers = modelInstance.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                var slotCount = Mathf.Max(1, renderer.sharedMaterials.Length);
                var materials = new Material[slotCount];
                for (var m = 0; m < slotCount; m++)
                {
                    materials[m] = material;
                }

                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }

            // 物理当たり判定は DOTS 側のプロキシコライダーへ一元化するため元モデルのコライダーを無効化
            var legacyColliders = modelInstance.GetComponentsInChildren<UnityEngine.Collider>(includeInactive: true);
            for (var i = 0; i < legacyColliders.Length; i++)
            {
                legacyColliders[i].enabled = false;
            }

            _cachedSourceModel = fractureAsset.SourceModel;
            _cachedUniformScale = fractureAsset.UniformScale;
            _cachedNormalizationOffset = fractureAsset.SourceNormalizationOffset;
            _cachedMaterial = material;
        }

        private void CreateProxyEntity(
            DestructionDemoEnvironment environment,
            FracturedMeshAsset fractureAsset,
            LocalTransform buildingTransform
        )
        {
            var boundsSize = math.max(
                new float3(DestructionConstants.MinColliderExtent * MinBoundsExtentFactor),
                (float3)fractureAsset.SourceBoundsSize
            );
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            _intactProxyCollider = PhysicsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = (float3)fractureAsset.SourceBoundsCenter,
                    Orientation = quaternion.identity,
                    Size = boundsSize,
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                physicsMaterial
            );

            var entityManager = environment.EntityManager;
            _intactProxyEntity = entityManager.CreateEntity();
            entityManager.AddComponentData(_intactProxyEntity, buildingTransform);
            entityManager.AddComponentData(
                _intactProxyEntity,
                new LocalToWorld
                {
                    Value = float4x4.TRS(buildingTransform.Position, buildingTransform.Rotation, new float3(1f)),
                }
            );
            entityManager.AddComponentData(_intactProxyEntity, new PhysicsCollider { Value = _intactProxyCollider });
            entityManager.AddSharedComponent(_intactProxyEntity, new PhysicsWorldIndex());
        }
    }
}
