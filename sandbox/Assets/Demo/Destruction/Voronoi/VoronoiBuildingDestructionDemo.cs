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
        private const float GuiPanelWidth = 310f;
        private const float GuiPanelHeight = 290f;
        private const float GuiClickGuardPadding = 4f;
        private const int DeferredDisposeFixedSteps = 2;
        private const float StatsUpdateIntervalSeconds = 0.1f;

        private static readonly float4 _floorColor = new float4(0.24f, 0.26f, 0.28f, 1f);
        private static readonly float3 _fallbackBlastCenter = new float3(0f, 1.5f, 0f);

        private struct PendingDisposal
        {
            public RuntimeClusterHandle Handle;
            public List<BlobAssetReference<Collider>> CustomColliders;
            public int RemainingFixedSteps;
        }

        [SerializeField]
        private VoronoiFractureAsset _fractureAsset;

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
        private RuntimeClusterHandle _clusterHandle;
        private readonly List<BlobAssetReference<Collider>> _ownedCustomColliders =
            new List<BlobAssetReference<Collider>>();
        private readonly List<Entity> _spawnedChunkEntities = new List<Entity>();
        private readonly List<PendingDisposal> _pendingDisposals = new List<PendingDisposal>();
        private Entity _floorEntity;
        private BlobAssetReference<Collider> _floorCollider;
        private Mesh _floorMesh;
        private Material _floorMaterial;
        private Material _fallbackChunkMaterial;
        private RenderMeshDescription _renderMeshDescription;
        private RenderMeshArray _cachedChunkRenderMeshArray;
        private VoronoiFractureAsset _cachedRenderAsset;
        private Material _cachedRenderMaterial;
        private int _cachedRenderChunkCount;
        private float _statsRefreshTimer;
        private int _activeClusterCount;
        private int _subClusterCount;
        private int _activeChunkCount;
        private int _detachedChunkCount;

        internal Entity ClusterEntity => _clusterHandle != null ? _clusterHandle.ClusterEntity : Entity.Null;
        internal int ActiveClusterCount => _activeClusterCount;
        internal int SubClusterCount => _subClusterCount;
        internal int ActiveChunkCount => _activeChunkCount;
        internal int DetachedChunkCount => _detachedChunkCount;
        internal IReadOnlyList<Entity> SpawnedChunkEntities => _spawnedChunkEntities;

        internal void SetFractureAsset(VoronoiFractureAsset asset)
        {
            _fractureAsset = asset;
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
            RebuildCluster();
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
            GUILayout.BeginArea(panelRect, "Voronoi Building Destruction Demo", GUI.skin.window);

            var configuredCells = _fractureAsset != null ? _fractureAsset.CellCount : 0;
            GUILayout.Label($"Voronoi Cells (Baked): {configuredCells}");
            GUILayout.Label($"Clusters: {_activeClusterCount} (SubClusters: {_subClusterCount})");
            GUILayout.Label($"Chunks: {_activeChunkCount} (Detached: {_detachedChunkCount})");
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Blast Center [Space]"))
            {
                SpawnCenterBlast();
            }

            if (GUILayout.Button("Reset [R]"))
            {
                RebuildCluster();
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
            GUILayout.Label("Left Click: Raycast Sphere Blast");
            GUILayout.Label("Space: Center Blast | R: Reset Building");

            GUILayout.EndArea();
        }

        private void OnDestroy()
        {
            if (_world != null && _world.IsCreated)
            {
                _entityManager.CompleteAllTrackedJobs();
            }

            DestroyClusterEntities(deferDisposal: false);
            FlushPendingDisposals(forceImmediate: true);
            CleanupFloor();
            DisposeQueries();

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

        internal void RebuildCluster()
        {
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            DestroyClusterEntities(deferDisposal: true);

            if (_fractureAsset == null)
            {
                return;
            }

            var sourceChunks = _fractureAsset.Chunks;
            var validIndices = new List<int>(sourceChunks.Count);
            for (var i = 0; i < sourceChunks.Count; i++)
            {
                if (sourceChunks[i].Mesh != null)
                {
                    validIndices.Add(i);
                }
            }

            if (validIndices.Count == 0)
            {
                return;
            }

            var material = ResolveChunkMaterial();
            var chunkCount = validIndices.Count;
            var chunkMeshes = new Mesh[chunkCount];
            var inputs = new NativeArray<ChunkBuildInput>(chunkCount, Allocator.Temp);
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();

            try
            {
                for (var i = 0; i < chunkCount; i++)
                {
                    var data = sourceChunks[validIndices[i]];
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
                settings.WorldPosition = float3.zero;
                settings.WorldRotation = quaternion.identity;
                settings.IsStaticCluster = true;
                settings.ProximityTolerance = Mathf.Max(0f, _proximityTolerance);
                // 0 指定で DestructibleGraphBuilder が各破片の StrainThreshold 最小値をボンド強度へ反映
                settings.DefaultConnectionStrength = 0f;
                settings.CollisionDamageScale = DemoCollisionDamageScale;
                settings.MinimumCollisionImpulse = DemoMinimumCollisionImpulse;
                settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

                _clusterHandle = DestructionFactory.CreateCluster(_entityManager, inputs, settings);
            }
            catch
            {
                DisposeColliderList(_ownedCustomColliders);
                throw;
            }
            finally
            {
                inputs.Dispose();
            }

            var renderMeshArray = GetOrCreateChunkRenderMeshArray(material, chunkMeshes);
            var chunkBuffer = _entityManager.GetBuffer<ClusterChunkElement>(_clusterHandle.ClusterEntity);
            var chunkEntities = new NativeArray<Entity>(chunkBuffer.Length, Allocator.Temp);
            try
            {
                for (var i = 0; i < chunkBuffer.Length; i++)
                {
                    chunkEntities[i] = chunkBuffer[i].ChunkEntity;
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

            _statsRefreshTimer = 0f;
            UpdateStats();
        }

        internal void SpawnCenterBlast()
        {
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            var center = _fractureAsset != null ? (float3)_fractureAsset.SourceBoundsCenter : _fallbackBlastCenter;
            SpawnSphereRequest(center);
        }

        internal void SpawnSphereRequest(float3 position)
        {
            if (_world == null || !_world.IsCreated)
            {
                return;
            }

            var requestEntity = _entityManager.CreateEntity();
            _entityManager.AddComponentData(
                requestEntity,
                DestructionFieldRequest.CreateSphere(position, _fieldRadius, _fieldStrain, _fieldImpulse)
            );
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
                _cachedRenderAsset == _fractureAsset
                && _cachedRenderMaterial == material
                && _cachedRenderChunkCount == chunkMeshes.Length
            )
            {
                return _cachedChunkRenderMeshArray;
            }

            _cachedChunkRenderMeshArray = new RenderMeshArray(new[] { material }, chunkMeshes);
            _cachedRenderAsset = _fractureAsset;
            _cachedRenderMaterial = material;
            _cachedRenderChunkCount = chunkMeshes.Length;
            return _cachedChunkRenderMeshArray;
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

            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                SpawnCenterBlast();
            }
            else if (keyboard.rKey.wasPressedThisFrame)
            {
                RebuildCluster();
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

            return _fractureAsset != null ? (float3)_fractureAsset.SourceBoundsCenter : _fallbackBlastCenter;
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
            for (var i = _pendingDisposals.Count - 1; i >= 0; i--)
            {
                var entry = _pendingDisposals[i];
                entry.RemainingFixedSteps--;
                if (forceImmediate || entry.RemainingFixedSteps <= 0)
                {
                    entry.Handle?.Dispose();
                    if (entry.CustomColliders != null)
                    {
                        DisposeColliderList(entry.CustomColliders);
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
