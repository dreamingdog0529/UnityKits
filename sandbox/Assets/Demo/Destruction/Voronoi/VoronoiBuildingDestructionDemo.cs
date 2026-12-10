using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Collider = Unity.Physics.Collider;
using Material = UnityEngine.Material;
using PhysicsBoxCollider = Unity.Physics.BoxCollider;

namespace UnityKits.Destruction.Sandbox
{
    public sealed class VoronoiBuildingDestructionDemo : MonoBehaviour
    {
        private const float FloorThickness = 1f;
        private const float FloorHalfExtent = 30f;
        private const float DefaultFieldRadius = 1.8f;
        private const float DefaultFieldStrain = 30f;
        private const float DefaultFieldImpulse = 10f;
        private const float DefaultFieldFalloffExponent = 1f;
        private const float DefaultProximityTolerance = 0.08f;
        private const float MinFieldRadius = 0.5f;
        private const float MaxFieldRadius = 5.0f;
        private const float MinFieldStrain = 5f;
        private const float MaxFieldStrain = 100f;
        private const float MinFieldImpulse = 0f;
        private const float MaxFieldImpulse = 35f;
        private const float DemoCollisionDamageScale = 1.5f;
        private const float DemoMinimumCollisionImpulse = 0.25f;
        private const float RaycastDistance = 200f;
        private const float GuiPanelMargin = 12f;
        private const float GuiPanelWidth = 320f;
        private const float GuiPanelHeight = 420f;
        private const float GuiClickGuardPadding = 4f;
        private const int MethodGridColumns = 2;
        private const int DeferredDisposeFixedSteps = 2;
        private const float StatsUpdateIntervalSeconds = 0.1f;

        private static readonly float4 _floorColor = new float4(0.24f, 0.26f, 0.28f, 1f);
        private static readonly float3 _fallbackBlastCenter = new float3(0f, 1.5f, 0f);

        private struct PendingDisposal
        {
            public RuntimeClusterHandle Handle;
            public List<BlobAssetReference<Collider>> CustomColliders;
            public BlobAssetReference<Collider> SingleCollider;
            public int RemainingFixedSteps;
        }

        private struct CachedRenderMeshEntry
        {
            public RenderMeshArray RenderMeshArray;
            public Material Material;
            public int ChunkCount;
        }

        [SerializeField]
        private VoronoiFractureAsset _fractureAsset;

        [SerializeField]
        private VoronoiFractureAsset[] _fractureAssets = Array.Empty<VoronoiFractureAsset>();

        [SerializeField]
        private float _fieldRadius = DefaultFieldRadius;

        [SerializeField]
        private float _fieldStrain = DefaultFieldStrain;

        [SerializeField]
        private float _fieldImpulse = DefaultFieldImpulse;

        [SerializeField]
        private float _proximityTolerance = DefaultProximityTolerance;

        private World _world;
        private EntityManager _entityManager;
        private EntityQuery _clusterQuery;
        private EntityQuery _requestQuery;
        private EntityQuery _physicsWorldQuery;
        private bool _queriesCreated;
        private bool _isIntact;
        private RuntimeClusterHandle _clusterHandle;
        private Entity _intactProxyEntity;
        private BlobAssetReference<Collider> _intactProxyCollider;
        private GameObject _intactModelRoot;
        private GameObject _cachedIntactSourceModel;
        private float _cachedIntactUniformScale;
        private Vector3 _cachedIntactNormalizationOffset;
        private Material _cachedIntactMaterial;
        private readonly List<int> _validChunkIndices = new List<int>();
        private readonly List<float> _intactAccumulatedStrain = new List<float>();
        private readonly List<float3> _intactAccumulatedImpulse = new List<float3>();
        private readonly List<float> _pendingStrainDeltas = new List<float>();
        private readonly List<float3> _pendingImpulseDeltas = new List<float3>();
        private readonly List<BlobAssetReference<Collider>> _ownedCustomColliders =
            new List<BlobAssetReference<Collider>>();
        private readonly List<Entity> _spawnedChunkEntities = new List<Entity>();
        private readonly List<PendingDisposal> _pendingDisposals = new List<PendingDisposal>();
        private readonly Dictionary<VoronoiFractureAsset, CachedRenderMeshEntry> _renderMeshCache =
            new Dictionary<VoronoiFractureAsset, CachedRenderMeshEntry>();
        private Entity _floorEntity;
        private BlobAssetReference<Collider> _floorCollider;
        private Mesh _floorMesh;
        private Material _floorMaterial;
        private Material _fallbackChunkMaterial;
        private RenderMeshDescription _renderMeshDescription;
        private float _statsRefreshTimer;
        private int _activeClusterCount;
        private int _subClusterCount;
        private int _activeChunkCount;
        private int _detachedChunkCount;
        private int _selectedMethodIndex;
        private string[] _cachedMethodLabels;

        internal bool IsIntact => _isIntact;
        internal VoronoiFractureAsset FractureAsset => _fractureAsset;
        internal IReadOnlyList<VoronoiFractureAsset> FractureAssets =>
            _fractureAssets ?? Array.Empty<VoronoiFractureAsset>();
        internal int SelectedMethodIndex => _selectedMethodIndex;
        internal GameObject IntactModelRoot => _intactModelRoot;
        internal Entity IntactProxyEntity => _intactProxyEntity;
        internal Entity ClusterEntity => _clusterHandle != null ? _clusterHandle.ClusterEntity : Entity.Null;
        internal int ActiveClusterCount => _activeClusterCount;
        internal int SubClusterCount => _subClusterCount;
        internal int ActiveChunkCount => _activeChunkCount;
        internal int DetachedChunkCount => _detachedChunkCount;
        internal IReadOnlyList<Entity> SpawnedChunkEntities => _spawnedChunkEntities;

        internal void SetFractureAsset(VoronoiFractureAsset asset)
        {
            _fractureAsset = asset;
            SyncSelectedMethodIndex();
        }

        internal void SetFractureAssets(VoronoiFractureAsset[] assets)
        {
            _fractureAssets = assets ?? Array.Empty<VoronoiFractureAsset>();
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
            if (_queriesCreated)
            {
                ResetToIntact();
            }

            return true;
        }

        internal bool SelectFractureMethod(DemoFractureMethod method)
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

        internal static Shader FindLitShader()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader != null)
            {
                return shader;
            }

            shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader != null)
            {
                return shader;
            }

            return Shader.Find("Standard");
        }

        private void Start()
        {
            InitializeWorldAndDemo();
        }

        internal void InitializeWorldAndDemo()
        {
            if (_queriesCreated)
            {
                return;
            }

            _world = World.DefaultGameObjectInjectionWorld;
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            _entityManager = _world.EntityManager;
            _clusterQuery = _entityManager.CreateEntityQuery(typeof(DestructibleCluster));
            _requestQuery = _entityManager.CreateEntityQuery(typeof(DestructionFieldRequest));
            _physicsWorldQuery = _entityManager.CreateEntityQuery(typeof(PhysicsWorldSingleton));
            _queriesCreated = true;

            InitializeFloorResources();
            CreateFloorEntity();
            SyncSelectedMethodIndex();
            ResetToIntact();
        }

        private void FixedUpdate()
        {
            FlushPendingDisposals(forceImmediate: false);
        }

        private void Update()
        {
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            HandleKeyboardInput();
            HandleMouseInput();

            _statsRefreshTimer += Time.unscaledDeltaTime;
            if (_statsRefreshTimer >= StatsUpdateIntervalSeconds)
            {
                _statsRefreshTimer = 0f;
                UpdateStats();
            }
        }

        private void OnGUI()
        {
            var panelRect = new Rect(GuiPanelMargin, GuiPanelMargin, GuiPanelWidth, GuiPanelHeight);
            GUILayout.BeginArea(panelRect, "Building Destruction Fracture Demo", GUI.skin.window);

            var methodName = _fractureAsset != null ? _fractureAsset.FractureMethod.ToString() : "None";
            var bakedCount = _fractureAsset != null ? _fractureAsset.Chunks.Count : 0;
            var stateLabel = _isIntact ? "Intact" : "Fractured";
            GUILayout.Label($"Method: {methodName} | State: {stateLabel}");
            GUILayout.Label($"Baked Pieces: {bakedCount}");
            GUILayout.Label($"Clusters: {_activeClusterCount} (SubClusters: {_subClusterCount})");
            GUILayout.Label($"Chunks: {_activeChunkCount} (Detached: {_detachedChunkCount})");

            var labels = GetMethodLabels();
            if (labels.Length > 0)
            {
                GUILayout.Space(4f);
                var nextMethod = GUILayout.SelectionGrid(_selectedMethodIndex, labels, MethodGridColumns);
                if (nextMethod != _selectedMethodIndex)
                {
                    SelectFractureMethod(nextMethod);
                }
            }

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Blast Center [Space]"))
            {
                SpawnCenterBlast();
            }

            if (GUILayout.Button("Reset [R]"))
            {
                ResetToIntact();
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label($"Radius: {_fieldRadius:F2}");
            _fieldRadius = GUILayout.HorizontalSlider(_fieldRadius, MinFieldRadius, MaxFieldRadius);

            GUILayout.Label($"Strain: {_fieldStrain:F1}");
            _fieldStrain = GUILayout.HorizontalSlider(_fieldStrain, MinFieldStrain, MaxFieldStrain);

            GUILayout.Label($"Impulse: {_fieldImpulse:F1}");
            _fieldImpulse = GUILayout.HorizontalSlider(_fieldImpulse, MinFieldImpulse, MaxFieldImpulse);

            GUILayout.Space(6f);
            GUILayout.Label("1-6: Switch Method | Left Click: Blast");
            GUILayout.Label("Space: Center Blast | R: Reset Building");

            GUILayout.EndArea();
        }

        private void OnDestroy()
        {
            if (_world != null && _world.IsCreated)
            {
                _entityManager.CompleteAllTrackedJobs();
            }

            DestroyIntactProxyEntity(deferDisposal: false);
            DestroyClusterEntities(deferDisposal: false);
            FlushPendingDisposals(forceImmediate: true);
            CleanupFloor();
            DisposeQueries();

            if (_intactModelRoot != null)
            {
                Destroy(_intactModelRoot);
                _intactModelRoot = null;
                _cachedIntactSourceModel = null;
                _cachedIntactMaterial = null;
            }

            _renderMeshCache.Clear();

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
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            DestroyClusterEntities(deferDisposal: true);
            DestroyIntactProxyEntity(deferDisposal: true);

            RefreshValidChunkIndices();
            ResetIntactAccumulatedStrain();

            if (_fractureAsset == null)
            {
                SetIntactModelVisible(false);
                _isIntact = false;
                _statsRefreshTimer = 0f;
                UpdateStats();
                return;
            }

            if (_fractureAsset.SourceModel == null)
            {
                SetIntactModelVisible(false);
                _isIntact = false;
                SpawnFracturedCluster(priorAccumulatedStrain: null, priorAccumulatedImpulse: null);
                return;
            }

            EnsureIntactModelInstance();
            _intactModelRoot.transform.SetPositionAndRotation(transform.position, transform.rotation);
            _intactModelRoot.transform.localScale = Vector3.one;
            SetIntactModelVisible(true);
            CreateIntactProxyEntity();
            _isIntact = true;

            _statsRefreshTimer = 0f;
            UpdateStats();
        }

        internal void SpawnCenterBlast()
        {
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            var localCenter = _fractureAsset != null ? (float3)_fractureAsset.SourceBoundsCenter : _fallbackBlastCenter;
            var worldCenter = TransformBuildingPoint(localCenter);
            SpawnSphereRequest(worldCenter);
        }

        internal void SpawnSphereRequest(float3 position)
        {
            SpawnSphereRequest(position, _fieldRadius, _fieldStrain, _fieldImpulse, DefaultFieldFalloffExponent);
        }

        internal void SpawnSphereRequest(
            float3 position,
            float radius,
            float strainAmount,
            float impulseStrength,
            float falloffExponent = DefaultFieldFalloffExponent
        )
        {
            if (
                _world == null
                || !_world.IsCreated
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
                if (!EvaluateIntactSphereField(in request, out var willFracture))
                {
                    return;
                }

                if (!willFracture)
                {
                    for (var i = 0; i < _pendingStrainDeltas.Count; i++)
                    {
                        _intactAccumulatedStrain[i] += _pendingStrainDeltas[i];
                        _intactAccumulatedImpulse[i] += _pendingImpulseDeltas[i];
                    }

                    return;
                }

                SwapToFracturedClusterAndEnqueue(in request);
                return;
            }

            EnqueueDestructionFieldRequest(in request);
        }

        internal void UpdateStats()
        {
            _activeClusterCount = 0;
            _subClusterCount = 0;
            _activeChunkCount = 0;
            _detachedChunkCount = 0;

            if (_world == null || !_world.IsCreated || !_queriesCreated)
            {
                return;
            }

            using var clusterData = _clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
            _activeClusterCount = clusterData.Length;
            for (var i = 0; i < clusterData.Length; i++)
            {
                if (clusterData[i].IgnoreAnchors != 0)
                {
                    _subClusterCount++;
                }
            }

            var primaryCluster = ClusterEntity;
            for (var i = _spawnedChunkEntities.Count - 1; i >= 0; i--)
            {
                var chunkEntity = _spawnedChunkEntities[i];
                if (!_entityManager.Exists(chunkEntity))
                {
                    _spawnedChunkEntities.RemoveAt(i);
                    continue;
                }

                _activeChunkCount++;
                if (!_entityManager.HasComponent<Parent>(chunkEntity))
                {
                    _detachedChunkCount++;
                }
                else if (primaryCluster != Entity.Null)
                {
                    var parent = _entityManager.GetComponentData<Parent>(chunkEntity).Value;
                    if (parent != primaryCluster)
                    {
                        _detachedChunkCount++;
                    }
                }
            }
        }

        private bool EvaluateIntactSphereField(in DestructionFieldRequest request, out bool willFracture)
        {
            willFracture = false;

            if (
                _fractureAsset == null
                || _validChunkIndices.Count == 0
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
            var buildingTransform = GetBuildingTransform();
            var sourceChunks = _fractureAsset.Chunks;

            _pendingStrainDeltas.Clear();
            _pendingImpulseDeltas.Clear();
            var anyAffected = false;

            for (var i = 0; i < _validChunkIndices.Count; i++)
            {
                var data = sourceChunks[_validChunkIndices[i]];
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
                    if (_intactAccumulatedStrain[i] + addedStrain >= threshold)
                    {
                        willFracture = true;
                    }
                }
            }

            return anyAffected;
        }

        private void SwapToFracturedClusterAndEnqueue(in DestructionFieldRequest triggerRequest)
        {
            // 先に破片クラスタ構築と描画付与を完了させ、例外時に無傷建物が消失する不整合を防止
            SpawnFracturedCluster(_intactAccumulatedStrain, _intactAccumulatedImpulse);

            SetIntactModelVisible(false);
            DestroyIntactProxyEntity(deferDisposal: true);
            _isIntact = false;
            ResetIntactAccumulatedStrain();

            EnqueueDestructionFieldRequest(in triggerRequest);
        }

        private void SpawnFracturedCluster(
            IReadOnlyList<float> priorAccumulatedStrain,
            IReadOnlyList<float3> priorAccumulatedImpulse
        )
        {
            if (_fractureAsset == null)
            {
                return;
            }

            RefreshValidChunkIndices();
            var chunkCount = _validChunkIndices.Count;
            if (chunkCount == 0)
            {
                return;
            }

            var sourceChunks = _fractureAsset.Chunks;
            var material = ResolveChunkMaterial();
            var chunkMeshes = new Mesh[chunkCount];
            var inputs = new NativeArray<ChunkBuildInput>(chunkCount, Allocator.Temp);
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var buildingTransform = GetBuildingTransform();

            try
            {
                for (var i = 0; i < chunkCount; i++)
                {
                    var data = sourceChunks[_validChunkIndices[i]];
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
                settings.ProximityTolerance = Mathf.Max(0f, _proximityTolerance);
                // 0 指定で DestructibleGraphBuilder が各破片の StrainThreshold 最小値をボンド強度へ反映
                settings.DefaultConnectionStrength = 0f;
                settings.CollisionDamageScale = DemoCollisionDamageScale;
                settings.MinimumCollisionImpulse = DemoMinimumCollisionImpulse;
                settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

                _clusterHandle = DestructionFactory.CreateCluster(_entityManager, inputs, settings);

                var renderMeshArray = GetOrCreateChunkRenderMeshArray(material, chunkMeshes);
                var chunkBuffer = _entityManager.GetBuffer<ClusterChunkElement>(_clusterHandle.ClusterEntity);
                var chunkEntities = new NativeArray<Entity>(chunkBuffer.Length, Allocator.Temp);
                var hasPriorDamage = false;

                try
                {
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
                    }

                    if (hasPriorDamage)
                    {
                        var cluster = _entityManager.GetComponentData<DestructibleCluster>(
                            _clusterHandle.ClusterEntity
                        );
                        cluster.IsDirty = 1;
                        _entityManager.SetComponentData(_clusterHandle.ClusterEntity, cluster);
                    }

                    for (var i = 0; i < chunkEntities.Length; i++)
                    {
                        var chunkEntity = chunkEntities[i];
                        _spawnedChunkEntities.Add(chunkEntity);
                        RenderMeshUtility.AddComponents(
                            chunkEntity,
                            _entityManager,
                            _renderMeshDescription,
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
                DestroyClusterEntities(deferDisposal: false);
                throw;
            }
            finally
            {
                inputs.Dispose();
            }

            _statsRefreshTimer = 0f;
            UpdateStats();
        }

        private void EnqueueDestructionFieldRequest(in DestructionFieldRequest request)
        {
            var requestEntity = _entityManager.CreateEntity();
            _entityManager.AddComponentData(requestEntity, request);
        }

        private void EnsureIntactModelInstance()
        {
            var material = ResolveChunkMaterial();
            if (
                _intactModelRoot != null
                && _cachedIntactSourceModel == _fractureAsset.SourceModel
                && Mathf.Approximately(_cachedIntactUniformScale, _fractureAsset.UniformScale)
                && (_cachedIntactNormalizationOffset - _fractureAsset.SourceNormalizationOffset).sqrMagnitude < 1e-8f
                && _cachedIntactMaterial == material
            )
            {
                return;
            }

            if (_intactModelRoot != null)
            {
                Destroy(_intactModelRoot);
                _intactModelRoot = null;
            }

            // 親オブジェクトの非単位スケール影響を避けるためルート直下へ配置し位置と回転のみ同期
            _intactModelRoot = new GameObject("IntactBuildingRoot");
            var rootTransform = _intactModelRoot.transform;
            rootTransform.SetPositionAndRotation(transform.position, transform.rotation);
            rootTransform.localScale = Vector3.one;

            var modelInstance = Instantiate(_fractureAsset.SourceModel, rootTransform, worldPositionStays: false);
            modelInstance.name = _fractureAsset.SourceModel.name;
            var modelTransform = modelInstance.transform;
            modelTransform.SetLocalPositionAndRotation(_fractureAsset.SourceNormalizationOffset, Quaternion.identity);
            modelTransform.localScale = Vector3.one * _fractureAsset.UniformScale;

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

            _cachedIntactSourceModel = _fractureAsset.SourceModel;
            _cachedIntactUniformScale = _fractureAsset.UniformScale;
            _cachedIntactNormalizationOffset = _fractureAsset.SourceNormalizationOffset;
            _cachedIntactMaterial = material;
        }

        private void SetIntactModelVisible(bool visible)
        {
            if (_intactModelRoot != null && _intactModelRoot.activeSelf != visible)
            {
                _intactModelRoot.SetActive(visible);
            }
        }

        private void CreateIntactProxyEntity()
        {
            var buildingTransform = GetBuildingTransform();
            var boundsSize = math.max(
                new float3(DestructionConstants.MinColliderExtent * 2f),
                (float3)_fractureAsset.SourceBoundsSize
            );
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            _intactProxyCollider = PhysicsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = (float3)_fractureAsset.SourceBoundsCenter,
                    Orientation = quaternion.identity,
                    Size = boundsSize,
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                physicsMaterial
            );

            _intactProxyEntity = _entityManager.CreateEntity();
            _entityManager.AddComponentData(_intactProxyEntity, buildingTransform);
            _entityManager.AddComponentData(
                _intactProxyEntity,
                new LocalToWorld
                {
                    Value = float4x4.TRS(buildingTransform.Position, buildingTransform.Rotation, new float3(1f)),
                }
            );
            _entityManager.AddComponentData(_intactProxyEntity, new PhysicsCollider { Value = _intactProxyCollider });
            _entityManager.AddSharedComponent(_intactProxyEntity, new PhysicsWorldIndex());
        }

        private void DestroyIntactProxyEntity(bool deferDisposal)
        {
            if (
                _world != null
                && _world.IsCreated
                && _intactProxyEntity != Entity.Null
                && _entityManager.Exists(_intactProxyEntity)
            )
            {
                _entityManager.CompleteAllTrackedJobs();
                _entityManager.DestroyEntity(_intactProxyEntity);
            }

            _intactProxyEntity = Entity.Null;

            if (_intactProxyCollider.IsCreated)
            {
                if (deferDisposal)
                {
                    _pendingDisposals.Add(
                        new PendingDisposal
                        {
                            SingleCollider = _intactProxyCollider,
                            RemainingFixedSteps = DeferredDisposeFixedSteps,
                        }
                    );
                }
                else
                {
                    _intactProxyCollider.Dispose();
                }

                _intactProxyCollider = default;
            }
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

        private void ResetIntactAccumulatedStrain()
        {
            _intactAccumulatedStrain.Clear();
            _intactAccumulatedImpulse.Clear();
            for (var i = 0; i < _validChunkIndices.Count; i++)
            {
                _intactAccumulatedStrain.Add(0f);
                _intactAccumulatedImpulse.Add(float3.zero);
            }
        }

        private LocalTransform GetBuildingTransform()
        {
            return LocalTransform.FromPositionRotation((float3)transform.position, (quaternion)transform.rotation);
        }

        private float3 TransformBuildingPoint(float3 localPoint)
        {
            var buildingTransform = GetBuildingTransform();
            return buildingTransform.TransformPoint(localPoint);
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

        private RenderMeshArray GetOrCreateChunkRenderMeshArray(Material material, Mesh[] chunkMeshes)
        {
            if (
                _fractureAsset != null
                && _renderMeshCache.TryGetValue(_fractureAsset, out var cached)
                && cached.Material == material
                && cached.ChunkCount == chunkMeshes.Length
            )
            {
                return cached.RenderMeshArray;
            }

            var renderMeshArray = new RenderMeshArray(new[] { material }, chunkMeshes);
            if (_fractureAsset != null)
            {
                _renderMeshCache[_fractureAsset] = new CachedRenderMeshEntry
                {
                    RenderMeshArray = renderMeshArray,
                    Material = material,
                    ChunkCount = chunkMeshes.Length,
                };
            }

            return renderMeshArray;
        }

        private void InitializeFloorResources()
        {
            var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _floorMesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tempCube);

            var shader = FindLitShader();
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
                var shader = FindLitShader();
                if (shader == null)
                {
                    throw new InvalidOperationException("No compatible Lit shader found for chunk rendering.");
                }

                _fallbackChunkMaterial = new Material(shader) { enableInstancing = true };
            }

            return _fallbackChunkMaterial;
        }

        private void CreateFloorEntity()
        {
            var floorHalfExtents = new float3(FloorHalfExtent, FloorThickness * 0.5f, FloorHalfExtent);
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            _floorCollider = PhysicsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = floorHalfExtents * 2f,
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                material
            );

            _floorEntity = _entityManager.CreateEntity();
            var floorPos = new float3(0f, -FloorThickness * 0.5f, 0f);
            _entityManager.AddComponentData(_floorEntity, LocalTransform.FromPosition(floorPos));
            _entityManager.AddComponentData(
                _floorEntity,
                new PostTransformMatrix
                {
                    Value = float4x4.Scale(floorHalfExtents.x * 2f, floorHalfExtents.y * 2f, floorHalfExtents.z * 2f),
                }
            );
            _entityManager.AddComponentData(
                _floorEntity,
                new LocalToWorld { Value = float4x4.TRS(floorPos, quaternion.identity, floorHalfExtents * 2f) }
            );
            _entityManager.AddComponentData(_floorEntity, new PhysicsCollider { Value = _floorCollider });
            _entityManager.AddSharedComponent(_floorEntity, new PhysicsWorldIndex());

            var floorRenderMeshArray = new RenderMeshArray(new[] { _floorMaterial }, new[] { _floorMesh });
            RenderMeshUtility.AddComponents(
                _floorEntity,
                _entityManager,
                _renderMeshDescription,
                floorRenderMeshArray,
                MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0)
            );
            _entityManager.AddComponentData(_floorEntity, new URPMaterialPropertyBaseColor { Value = _floorColor });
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

        private void HandleMouseInput()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
            {
                return;
            }

            var screenPos = mouse.position.ReadValue();
            var guiY = Screen.height - screenPos.y;
            var guardWidth = GuiPanelMargin + GuiPanelWidth + GuiClickGuardPadding;
            var guardHeight = GuiPanelMargin + GuiPanelHeight + GuiClickGuardPadding;
            if (screenPos.x <= guardWidth && guiY <= guardHeight)
            {
                return;
            }

            var cam = Camera.main;
            if (cam == null)
            {
                return;
            }

            var ray = cam.ScreenPointToRay(screenPos);
            var hitPosition = ResolveRayTarget(ray);
            SpawnSphereRequest(hitPosition);
        }

        private float3 ResolveRayTarget(UnityEngine.Ray ray)
        {
            if (_queriesCreated && !_physicsWorldQuery.IsEmptyIgnoreFilter)
            {
                var physicsWorld = _physicsWorldQuery.GetSingleton<PhysicsWorldSingleton>();
                var input = new RaycastInput
                {
                    Start = ray.origin,
                    End = ray.origin + ray.direction * RaycastDistance,
                    Filter = CollisionFilter.Default,
                };

                if (physicsWorld.CastRay(input, out var hit))
                {
                    return hit.Position;
                }
            }

            var groundPlane = new UnityEngine.Plane(Vector3.up, Vector3.zero);
            if (groundPlane.Raycast(ray, out var enter))
            {
                return ray.GetPoint(enter);
            }

            var localCenter = _fractureAsset != null ? (float3)_fractureAsset.SourceBoundsCenter : _fallbackBlastCenter;
            return TransformBuildingPoint(localCenter);
        }

        private void DestroyClusterEntities(bool deferDisposal)
        {
            if (_world != null && _world.IsCreated && _queriesCreated)
            {
                _entityManager.CompleteAllTrackedJobs();
                _entityManager.DestroyEntity(_requestQuery);
                _entityManager.DestroyEntity(_clusterQuery);

                for (var i = 0; i < _spawnedChunkEntities.Count; i++)
                {
                    var entity = _spawnedChunkEntities[i];
                    if (_entityManager.Exists(entity))
                    {
                        _entityManager.DestroyEntity(entity);
                    }
                }
            }

            _spawnedChunkEntities.Clear();

            var collidersToRelease =
                _ownedCustomColliders.Count > 0 ? new List<BlobAssetReference<Collider>>(_ownedCustomColliders) : null;
            _ownedCustomColliders.Clear();

            if (_clusterHandle != null || collidersToRelease != null)
            {
                if (deferDisposal)
                {
                    // 物理ワールドの次ステップ参照完了後に解放するため遅延破棄キューへ退避
                    _pendingDisposals.Add(
                        new PendingDisposal
                        {
                            Handle = _clusterHandle,
                            CustomColliders = collidersToRelease,
                            RemainingFixedSteps = DeferredDisposeFixedSteps,
                        }
                    );
                }
                else
                {
                    _clusterHandle?.Dispose();
                    if (collidersToRelease != null)
                    {
                        DisposeColliderList(collidersToRelease);
                    }
                }

                _clusterHandle = null;
            }
        }

        private void FlushPendingDisposals(bool forceImmediate)
        {
            var jobsCompleted = false;
            for (var i = _pendingDisposals.Count - 1; i >= 0; i--)
            {
                var entry = _pendingDisposals[i];
                entry.RemainingFixedSteps--;
                if (forceImmediate || entry.RemainingFixedSteps <= 0)
                {
                    if (!jobsCompleted && _world != null && _world.IsCreated)
                    {
                        _entityManager.CompleteAllTrackedJobs();
                        jobsCompleted = true;
                    }

                    entry.Handle?.Dispose();
                    if (entry.CustomColliders != null)
                    {
                        DisposeColliderList(entry.CustomColliders);
                    }

                    if (entry.SingleCollider.IsCreated)
                    {
                        entry.SingleCollider.Dispose();
                    }

                    _pendingDisposals.RemoveAt(i);
                }
                else
                {
                    _pendingDisposals[i] = entry;
                }
            }
        }

        private static void DisposeColliderList(List<BlobAssetReference<Collider>> colliders)
        {
            for (var i = 0; i < colliders.Count; i++)
            {
                if (colliders[i].IsCreated)
                {
                    colliders[i].Dispose();
                }
            }

            colliders.Clear();
        }

        private void CleanupFloor()
        {
            if (
                _world != null
                && _world.IsCreated
                && _floorEntity != Entity.Null
                && _entityManager.Exists(_floorEntity)
            )
            {
                _entityManager.DestroyEntity(_floorEntity);
            }

            _floorEntity = Entity.Null;

            if (_floorCollider.IsCreated)
            {
                _floorCollider.Dispose();
                _floorCollider = default;
            }
        }

        private void DisposeQueries()
        {
            if (!_queriesCreated)
            {
                return;
            }

            if (_world != null && _world.IsCreated)
            {
                _clusterQuery.Dispose();
                _requestQuery.Dispose();
                _physicsWorldQuery.Dispose();
            }

            _queriesCreated = false;
        }
    }
}
