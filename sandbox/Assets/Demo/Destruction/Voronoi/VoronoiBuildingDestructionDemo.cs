using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityKits.Destruction;

namespace UnityKits.Sandbox.DestructionDemo
{
    public sealed class VoronoiBuildingDestructionDemo : MonoBehaviour
    {
        private const float DefaultFieldRadius = 1.8f;
        private const float DefaultFieldStrain = 30f;
        private const float DefaultFieldImpulse = 10f;
        private const float DefaultProximityTolerance = 0.08f;
        private const float StatsUpdateIntervalSeconds = 0.1f;

        private static readonly float3 _fallbackBlastCenter = new float3(0f, 1.5f, 0f);

        [SerializeField]
        private FracturedMeshAsset _fractureAsset;

        [SerializeField]
        private FracturedMeshAsset[] _fractureAssets = Array.Empty<FracturedMeshAsset>();

        [SerializeField]
        private float _fieldRadius = DefaultFieldRadius;

        [SerializeField]
        private float _fieldStrain = DefaultFieldStrain;

        [SerializeField]
        private float _fieldImpulse = DefaultFieldImpulse;

        [SerializeField]
        private float _proximityTolerance = DefaultProximityTolerance;

        private readonly DestructionDemoEnvironment _environment = new DestructionDemoEnvironment();
        private readonly VoronoiIntactBuildingController _intactController = new VoronoiIntactBuildingController();
        private readonly VoronoiFracturedClusterController _clusterController = new VoronoiFracturedClusterController();
        private readonly List<int> _validChunkIndices = new List<int>();
        private bool _isIntact;
        private Mesh _floorMesh;
        private Material _floorMaterial;
        private Material _fallbackChunkMaterial;
        private RenderMeshDescription _renderMeshDescription;
        private float _statsRefreshTimer;
        private int _selectedMethodIndex;
        private string[] _cachedMethodLabels;

        internal bool IsIntact => _isIntact;
        internal FracturedMeshAsset FractureAsset => _fractureAsset;
        internal IReadOnlyList<FracturedMeshAsset> FractureAssets =>
            _fractureAssets ?? Array.Empty<FracturedMeshAsset>();
        internal int SelectedMethodIndex => _selectedMethodIndex;
        internal GameObject IntactModelRoot => _intactController.IntactModelRoot;
        internal Entity IntactProxyEntity => _intactController.IntactProxyEntity;
        internal Entity ClusterEntity => _clusterController.ClusterEntity;
        internal int ActiveClusterCount => _clusterController.ActiveClusterCount;
        internal int SubClusterCount => _clusterController.SubClusterCount;
        internal int ActiveChunkCount => _clusterController.ActiveChunkCount;
        internal int DetachedChunkCount => _clusterController.DetachedChunkCount;
        internal IReadOnlyList<Entity> SpawnedChunkEntities => _clusterController.SpawnedChunkEntities;

        internal void SetFractureAsset(FracturedMeshAsset asset)
        {
            _fractureAsset = asset;
            SyncSelectedMethodIndex();
        }

        internal void SetFractureAssets(FracturedMeshAsset[] assets)
        {
            _fractureAssets = assets ?? Array.Empty<FracturedMeshAsset>();
            _cachedMethodLabels = null;
            if (_fractureAssets.Length > 0)
            {
                _fractureAsset = _fractureAssets[0];
                _selectedMethodIndex = 0;
            }
            else
            {
                _selectedMethodIndex = 0;
            }
        }

        internal bool SelectFractureMethod(int index)
        {
            if (_fractureAssets == null || index < 0 || index >= _fractureAssets.Length)
            {
                return false;
            }

            var target = _fractureAssets[index];
            if (target == null)
            {
                return false;
            }

            if (index == _selectedMethodIndex && _fractureAsset == target && _isIntact)
            {
                return true;
            }

            _selectedMethodIndex = index;
            _fractureAsset = target;
            if (_environment.IsReady)
            {
                ResetToIntact();
            }

            return true;
        }

        internal bool SelectFractureMethod(FractureMethodKind method)
        {
            if (_fractureAssets == null)
            {
                return false;
            }

            for (var i = 0; i < _fractureAssets.Length; i++)
            {
                if (_fractureAssets[i] != null && _fractureAssets[i].FractureMethod == method)
                {
                    return SelectFractureMethod(i);
                }
            }

            return false;
        }

        private void Start()
        {
            InitializeWorldAndDemo();
        }

        internal void InitializeWorldAndDemo()
        {
            if (_environment.IsReady)
            {
                return;
            }

            if (!_environment.Initialize())
            {
                return;
            }

            InitializeFloorResources();
            _environment.CreateFloorEntity(_floorMaterial, _floorMesh, _renderMeshDescription);
            SyncSelectedMethodIndex();
            ResetToIntact();
        }

        private void FixedUpdate()
        {
            _environment.FlushPendingDisposals(forceImmediate: false);
        }

        private void Update()
        {
            if (!_environment.IsReady)
            {
                return;
            }

            HandleKeyboardInput();
            HandlePointerInput();

            _statsRefreshTimer += Time.unscaledDeltaTime;
            if (_statsRefreshTimer >= StatsUpdateIntervalSeconds)
            {
                _statsRefreshTimer = 0f;
                UpdateStats();
            }
        }

        private void OnGUI()
        {
            var methodName = _fractureAsset != null ? _fractureAsset.FractureMethod.ToString() : "None";
            var bakedCount = _fractureAsset != null ? _fractureAsset.Chunks.Count : 0;
            var command = VoronoiDemoGui.Draw(
                methodName,
                bakedCount,
                _isIntact,
                ActiveClusterCount,
                SubClusterCount,
                ActiveChunkCount,
                DetachedChunkCount,
                GetMethodLabels(),
                _selectedMethodIndex,
                ref _fieldRadius,
                ref _fieldStrain,
                ref _fieldImpulse,
                out var requestedMethodIndex
            );

            switch (command)
            {
                case VoronoiDemoGuiCommand.SelectMethod:
                    SelectFractureMethod(requestedMethodIndex);
                    break;
                case VoronoiDemoGuiCommand.BlastCenter:
                    SpawnCenterBlast();
                    break;
                case VoronoiDemoGuiCommand.Reset:
                    ResetToIntact();
                    break;
            }
        }

        private void OnDestroy()
        {
            _environment.CompleteAllTrackedJobs();
            _intactController.Dispose(_environment);
            _clusterController.DestroyClusterEntities(_environment, deferDisposal: false);
            _environment.Dispose();

            if (_floorMaterial != null)
            {
                Destroy(_floorMaterial);
                _floorMaterial = null;
            }

            if (_fallbackChunkMaterial != null)
            {
                Destroy(_fallbackChunkMaterial);
                _fallbackChunkMaterial = null;
            }
        }

        internal void ResetToIntact()
        {
            if (!_environment.IsReady)
            {
                return;
            }

            _clusterController.DestroyClusterEntities(_environment, deferDisposal: true);
            _intactController.DestroyProxyEntity(_environment, deferDisposal: true);

            RefreshValidChunkIndices();
            _intactController.ResetAccumulatedDamage(_validChunkIndices.Count);

            if (_fractureAsset == null)
            {
                _intactController.SetVisible(false);
                _isIntact = false;
                _statsRefreshTimer = 0f;
                UpdateStats();
                return;
            }

            if (_fractureAsset.SourceModel == null)
            {
                _intactController.SetVisible(false);
                _isIntact = false;
                SpawnFracturedCluster(priorAccumulatedStrain: null, priorAccumulatedImpulse: null);
                return;
            }

            _intactController.SetupIntactState(
                _environment,
                _fractureAsset,
                ResolveChunkMaterial(),
                transform,
                GetBuildingTransform(),
                _validChunkIndices.Count
            );
            _isIntact = true;

            _statsRefreshTimer = 0f;
            UpdateStats();
        }

        internal void SpawnCenterBlast()
        {
            if (!_environment.IsReady)
            {
                return;
            }

            SpawnSphereRequest(GetWorldBlastCenter());
        }

        internal void SpawnSphereRequest(float3 position)
        {
            SpawnSphereRequest(
                position,
                _fieldRadius,
                _fieldStrain,
                _fieldImpulse,
                DestructionDemoConstants.DefaultFieldFalloffExponent
            );
        }

        internal void SpawnSphereRequest(
            float3 position,
            float radius,
            float strainAmount,
            float impulseStrength,
            float falloffExponent = DestructionDemoConstants.DefaultFieldFalloffExponent
        )
        {
            if (
                !_environment.IsReady
                || !math.all(math.isfinite(position))
                || !math.isfinite(radius)
                || !math.isfinite(strainAmount)
                || !math.isfinite(impulseStrength)
                || !math.isfinite(falloffExponent)
            )
            {
                return;
            }

            var request = DestructionFieldRequest.CreateSphere(
                position,
                radius,
                strainAmount,
                impulseStrength,
                falloffExponent
            );

            if (_isIntact)
            {
                if (
                    !_intactController.EvaluateSphereField(
                        _fractureAsset,
                        _validChunkIndices,
                        GetBuildingTransform(),
                        in request,
                        out var willFracture
                    )
                )
                {
                    return;
                }

                if (!willFracture)
                {
                    _intactController.CommitPendingDamage();
                    return;
                }

                SwapToFracturedClusterAndEnqueue(in request);
                return;
            }

            _environment.EnqueueDestructionFieldRequest(in request);
        }

        internal void UpdateStats()
        {
            _clusterController.UpdateStats(_environment);
        }

        private void SwapToFracturedClusterAndEnqueue(in DestructionFieldRequest triggerRequest)
        {
            // 先に破片クラスタ構築と描画付与を完了させ、例外時に無傷建物が消失する不整合を防止
            SpawnFracturedCluster(_intactController.AccumulatedStrain, _intactController.AccumulatedImpulse);

            _intactController.SetVisible(false);
            _intactController.DestroyProxyEntity(_environment, deferDisposal: true);
            _isIntact = false;
            _intactController.ResetAccumulatedDamage(_validChunkIndices.Count);

            _environment.EnqueueDestructionFieldRequest(in triggerRequest);
        }

        private void SpawnFracturedCluster(
            IReadOnlyList<float> priorAccumulatedStrain,
            IReadOnlyList<float3> priorAccumulatedImpulse
        )
        {
            RefreshValidChunkIndices();
            _clusterController.SpawnCluster(
                _environment,
                _fractureAsset,
                _validChunkIndices,
                GetBuildingTransform(),
                _proximityTolerance,
                ResolveChunkMaterial(),
                _renderMeshDescription,
                priorAccumulatedStrain,
                priorAccumulatedImpulse
            );
            _statsRefreshTimer = 0f;
        }

        private void SyncSelectedMethodIndex()
        {
            if (_fractureAssets == null || _fractureAssets.Length == 0)
            {
                _selectedMethodIndex = 0;
                return;
            }

            if (_fractureAsset == null)
            {
                _fractureAsset = _fractureAssets[0];
                _selectedMethodIndex = 0;
                return;
            }

            for (var i = 0; i < _fractureAssets.Length; i++)
            {
                if (_fractureAssets[i] == _fractureAsset)
                {
                    _selectedMethodIndex = i;
                    return;
                }
            }
        }

        private string[] GetMethodLabels()
        {
            if (_fractureAssets == null || _fractureAssets.Length == 0)
            {
                return Array.Empty<string>();
            }

            if (_cachedMethodLabels != null && _cachedMethodLabels.Length == _fractureAssets.Length)
            {
                return _cachedMethodLabels;
            }

            _cachedMethodLabels = new string[_fractureAssets.Length];
            for (var i = 0; i < _fractureAssets.Length; i++)
            {
                var asset = _fractureAssets[i];
                _cachedMethodLabels[i] = asset != null ? $"[{i + 1}] {asset.FractureMethod}" : $"[{i + 1}] Empty";
            }

            return _cachedMethodLabels;
        }

        private void RefreshValidChunkIndices()
        {
            _validChunkIndices.Clear();
            if (_fractureAsset == null)
            {
                return;
            }

            var sourceChunks = _fractureAsset.Chunks;
            for (var i = 0; i < sourceChunks.Count; i++)
            {
                if (sourceChunks[i].Mesh != null)
                {
                    _validChunkIndices.Add(i);
                }
            }
        }

        private LocalTransform GetBuildingTransform()
        {
            return LocalTransform.FromPositionRotation((float3)transform.position, (quaternion)transform.rotation);
        }

        private float3 GetWorldBlastCenter()
        {
            var localCenter = _fractureAsset != null ? (float3)_fractureAsset.SourceBoundsCenter : _fallbackBlastCenter;
            return GetBuildingTransform().TransformPoint(localCenter);
        }

        private void InitializeFloorResources()
        {
            _floorMesh = DestructionDemoEnvironment.LoadPrimitiveCubeMesh();
            var shader = DestructionDemoEnvironment.FindLitShader();
            if (shader == null)
            {
                throw new InvalidOperationException("No compatible Lit shader found for Voronoi demo.");
            }

            _floorMaterial = new Material(shader) { enableInstancing = true };
            _renderMeshDescription = new RenderMeshDescription(
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true
            );
        }

        private Material ResolveChunkMaterial()
        {
            if (_fractureAsset != null && _fractureAsset.ExteriorMaterial != null)
            {
                return _fractureAsset.ExteriorMaterial;
            }

            if (_fallbackChunkMaterial == null)
            {
                var shader = DestructionDemoEnvironment.FindLitShader();
                if (shader == null)
                {
                    throw new InvalidOperationException("No compatible Lit shader found for chunk rendering.");
                }

                _fallbackChunkMaterial = new Material(shader) { enableInstancing = true };
            }

            return _fallbackChunkMaterial;
        }

        private void HandleKeyboardInput()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.digit1Key.wasPressedThisFrame)
            {
                SelectFractureMethod(0);
            }
            else if (keyboard.digit2Key.wasPressedThisFrame)
            {
                SelectFractureMethod(1);
            }
            else if (keyboard.digit3Key.wasPressedThisFrame)
            {
                SelectFractureMethod(2);
            }
            else if (keyboard.digit4Key.wasPressedThisFrame)
            {
                SelectFractureMethod(3);
            }
            else if (keyboard.digit5Key.wasPressedThisFrame)
            {
                SelectFractureMethod(4);
            }
            else if (keyboard.digit6Key.wasPressedThisFrame)
            {
                SelectFractureMethod(5);
            }
            else if (keyboard.spaceKey.wasPressedThisFrame)
            {
                SpawnCenterBlast();
            }
            else if (keyboard.rKey.wasPressedThisFrame)
            {
                ResetToIntact();
            }
        }

        private void HandlePointerInput()
        {
            if (
                _environment.TryResolvePointerBlastPosition(
                    VoronoiDemoGui.PanelWidth,
                    VoronoiDemoGui.PanelHeight,
                    GetWorldBlastCenter(),
                    out var hitPosition
                )
            )
            {
                SpawnSphereRequest(hitPosition);
            }
        }
    }
}
