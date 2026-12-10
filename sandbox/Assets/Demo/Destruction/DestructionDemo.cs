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
using UnityKits.Destruction;
using UnityKits.Sandbox.DemoCommon;
using Collider = Unity.Physics.Collider;
using Material = UnityEngine.Material;
using PhysicsBoxCollider = Unity.Physics.BoxCollider;

public sealed class DestructionDemo : MonoBehaviour
{
    private const int MinGridSize = 2;
    private const int MaxGridSize = 6;
    private const float DefaultChunkSize = 0.8f;
    private const float ChunkVisualGapScale = 0.96f;
    private const float FloorThickness = 1f;
    private const float FloorHalfExtent = 30f;
    private const float DefaultFieldRadius = 1.6f;
    private const float DefaultFieldStrain = 25f;
    private const float DefaultFieldImpulse = 8f;
    private const float DemoCollisionDamageScale = 1.5f;
    private const float DemoMinimumCollisionImpulse = 0.25f;
    private const float RaycastDistance = 200f;
    private const float GuiPanelMargin = 12f;
    private const float GuiPanelWidth = 300f;
    private const float GuiPanelHeight = 356f;
    private const float GuiClickGuardPadding = 4f;
    private const int DeferredDisposeFixedSteps = 2;

    private static readonly float4 AnchorColor = new float4(0.32f, 0.36f, 0.42f, 1f);
    private static readonly float4 PrimaryClusterColor = new float4(0.22f, 0.55f, 0.88f, 1f);
    private static readonly float4 SubClusterColor = new float4(0.95f, 0.58f, 0.16f, 1f);
    private static readonly float4 DebrisColor = new float4(0.88f, 0.28f, 0.25f, 1f);
    private static readonly float4 FloorColor = new float4(0.24f, 0.26f, 0.28f, 1f);

    private struct PendingHandleDisposal
    {
        public RuntimeClusterHandle Handle;
        public int RemainingFixedSteps;
    }

    [SerializeField]
    private int _gridSize = 4;

    [SerializeField]
    private float _fieldRadius = DefaultFieldRadius;

    [SerializeField]
    private float _fieldStrain = DefaultFieldStrain;

    [SerializeField]
    private float _fieldImpulse = DefaultFieldImpulse;

    private World _world;
    private EntityManager _entityManager;
    private EntityQuery _clusterQuery;
    private EntityQuery _requestQuery;
    private EntityQuery _physicsWorldQuery;
    private bool _queriesCreated;
    private RuntimeClusterHandle _clusterHandle;
    private Entity _floorEntity;
    private BlobAssetReference<Collider> _floorCollider;
    private Mesh _cubeMesh;
    private Material _chunkMaterial;
    private RenderMeshArray _renderMeshArray;
    private RenderMeshDescription _renderMeshDescription;
    private readonly List<Entity> _spawnedChunkEntities = new List<Entity>();
    private readonly List<PendingHandleDisposal> _pendingDisposeHandles = new List<PendingHandleDisposal>();
    private int _activeClusterCount;
    private int _subClusterCount;
    private int _activeChunkCount;

    private void Start()
    {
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

        InitializeRenderingResources();
        CreateFloorEntity();
        RebuildCluster(_gridSize);
    }

    private void FixedUpdate()
    {
        FlushPendingHandleDisposals(forceImmediate: false);
    }

    private void Update()
    {
        if (_world == null || !_world.IsCreated)
        {
            return;
        }

        HandleKeyboardInput();
        HandlePointerInput();
        UpdateChunkColorsAndStats();
    }

    private void OnGUI()
    {
        var previousMatrix = DemoGuiLayout.BeginScaledGui(
            GuiPanelWidth,
            GuiPanelHeight,
            GuiPanelMargin,
            out var layout
        );
        GUILayout.BeginArea(layout.PanelRect, "UnityKits.Destruction Demo (Entities Graphics)", GUI.skin.window);

        GUILayout.Label($"Grid: {_gridSize}x{_gridSize}x{_gridSize}");
        GUILayout.Label($"Clusters: {_activeClusterCount} (SubClusters: {_subClusterCount})");
        GUILayout.Label($"Active Chunks: {_activeChunkCount}");
        GUILayout.Space(6f);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("3x3x3 [1]"))
        {
            RebuildCluster(3);
        }
        if (GUILayout.Button("4x4x4 [2]"))
        {
            RebuildCluster(4);
        }
        if (GUILayout.Button("5x5x5 [3]"))
        {
            RebuildCluster(5);
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Blast Center [Space]"))
        {
            SpawnCenterBlast();
        }
        if (GUILayout.Button("Reset [R]"))
        {
            RebuildCluster(_gridSize);
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUILayout.Label($"Radius: {_fieldRadius:F2}");
        _fieldRadius = GUILayout.HorizontalSlider(_fieldRadius, 0.5f, 4.0f);

        GUILayout.Label($"Strain: {_fieldStrain:F1}");
        _fieldStrain = GUILayout.HorizontalSlider(_fieldStrain, 5f, 80f);

        GUILayout.Label($"Impulse: {_fieldImpulse:F1}");
        _fieldImpulse = GUILayout.HorizontalSlider(_fieldImpulse, 0f, 30f);

        GUILayout.Space(6f);
        GUILayout.Label("Click / Tap: Sphere Destruction Field");
        GUILayout.Label("Blue: Parent | Orange: SubCluster | Red: Debris");
        GUILayout.Space(6f);
        DemoGuiLayout.DrawBackToMenuButton();

        GUILayout.EndArea();
        DemoGuiLayout.EndScaledGui(previousMatrix);
    }

    private void OnDestroy()
    {
        if (_world != null && _world.IsCreated)
        {
            _entityManager.CompleteAllTrackedJobs();
        }

        DestroyClusterEntities(deferHandleDisposal: false);
        FlushPendingHandleDisposals(forceImmediate: true);
        CleanupFloor();
        DisposeQueries();

        if (_chunkMaterial != null)
        {
            Destroy(_chunkMaterial);
            _chunkMaterial = null;
        }
    }

    private void InitializeRenderingResources()
    {
        var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _cubeMesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tempCube);

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Universal Render Pipeline/Simple Lit");
        }
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }
        _chunkMaterial = new Material(shader) { enableInstancing = true };

        _renderMeshArray = new RenderMeshArray(new[] { _chunkMaterial }, new[] { _cubeMesh });
        _renderMeshDescription = new RenderMeshDescription(
            shadowCastingMode: ShadowCastingMode.On,
            receiveShadows: true
        );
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

        RenderMeshUtility.AddComponents(
            _floorEntity,
            _entityManager,
            _renderMeshDescription,
            _renderMeshArray,
            MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0)
        );
        _entityManager.AddComponentData(_floorEntity, new URPMaterialPropertyBaseColor { Value = FloorColor });
    }

    private void RebuildCluster(int size)
    {
        DestroyClusterEntities(deferHandleDisposal: true);
        _gridSize = math.clamp(size, MinGridSize, MaxGridSize);

        var halfHeight = _gridSize * DefaultChunkSize * 0.5f;
        var settings = ClusterCreationSettings.Default;
        settings.WorldPosition = new float3(0f, halfHeight, 0f);
        settings.IsStaticCluster = true;
        settings.CollisionDamageScale = DemoCollisionDamageScale;
        settings.MinimumCollisionImpulse = DemoMinimumCollisionImpulse;
        settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

        _clusterHandle = DestructionFactory.CreateGridCluster(
            _entityManager,
            new int3(_gridSize, _gridSize, _gridSize),
            new float3(DefaultChunkSize),
            settings,
            anchorBottomLayer: true
        );

        var chunkBuffer = _entityManager.GetBuffer<ClusterChunkElement>(_clusterHandle.ClusterEntity);
        var chunkEntities = new NativeArray<Entity>(chunkBuffer.Length, Allocator.Temp);
        try
        {
            for (var i = 0; i < chunkBuffer.Length; i++)
            {
                chunkEntities[i] = chunkBuffer[i].ChunkEntity;
            }

            var visualScale = float4x4.Scale(DefaultChunkSize * ChunkVisualGapScale);
            for (var i = 0; i < chunkEntities.Length; i++)
            {
                var chunkEntity = chunkEntities[i];
                _spawnedChunkEntities.Add(chunkEntity);

                _entityManager.AddComponentData(chunkEntity, new PostTransformMatrix { Value = visualScale });
                RenderMeshUtility.AddComponents(
                    chunkEntity,
                    _entityManager,
                    _renderMeshDescription,
                    _renderMeshArray,
                    MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0)
                );
                _entityManager.AddComponentData(
                    chunkEntity,
                    new URPMaterialPropertyBaseColor { Value = PrimaryClusterColor }
                );
            }
        }
        finally
        {
            chunkEntities.Dispose();
        }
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
            RebuildCluster(_gridSize);
        }
        else if (keyboard.digit1Key.wasPressedThisFrame)
        {
            RebuildCluster(3);
        }
        else if (keyboard.digit2Key.wasPressedThisFrame)
        {
            RebuildCluster(4);
        }
        else if (keyboard.digit3Key.wasPressedThisFrame)
        {
            RebuildCluster(5);
        }
    }

    private void HandlePointerInput()
    {
        if (!DemoPointerInput.TryGetPrimaryPress(out var screenPos))
        {
            return;
        }

        var layout = DemoGuiLayout.ComputeCurrentPanelLayout(GuiPanelWidth, GuiPanelHeight, GuiPanelMargin);
        if (DemoGuiLayout.IsScreenPointInsidePanel(screenPos, Screen.height, layout, GuiClickGuardPadding))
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

        return new float3(0f, _gridSize * DefaultChunkSize * 0.5f, 0f);
    }

    private void SpawnCenterBlast()
    {
        var center = new float3(0f, _gridSize * DefaultChunkSize * 0.5f, 0f);
        SpawnSphereRequest(center);
    }

    private void SpawnSphereRequest(float3 position)
    {
        var requestEntity = _entityManager.CreateEntity();
        _entityManager.AddComponentData(
            requestEntity,
            DestructionFieldRequest.CreateSphere(position, _fieldRadius, _fieldStrain, _fieldImpulse)
        );
    }

    private void UpdateChunkColorsAndStats()
    {
        if (!_queriesCreated)
        {
            return;
        }

        using var clusters = _clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
        _activeClusterCount = clusters.Length;
        _subClusterCount = 0;
        for (var i = 0; i < clusters.Length; i++)
        {
            if (clusters[i].IgnoreAnchors != 0)
            {
                _subClusterCount++;
            }
        }

        var activeChunks = 0;
        for (var i = _spawnedChunkEntities.Count - 1; i >= 0; i--)
        {
            var chunkEntity = _spawnedChunkEntities[i];
            if (!_entityManager.Exists(chunkEntity))
            {
                _spawnedChunkEntities.RemoveAt(i);
                continue;
            }

            activeChunks++;
            var color = ResolveChunkColor(chunkEntity);
            if (_entityManager.HasComponent<URPMaterialPropertyBaseColor>(chunkEntity))
            {
                var current = _entityManager.GetComponentData<URPMaterialPropertyBaseColor>(chunkEntity).Value;
                if (!math.all(current == color))
                {
                    _entityManager.SetComponentData(chunkEntity, new URPMaterialPropertyBaseColor { Value = color });
                }
            }
        }

        _activeChunkCount = activeChunks;
    }

    private float4 ResolveChunkColor(Entity chunkEntity)
    {
        if (!_entityManager.HasComponent<Parent>(chunkEntity))
        {
            return DebrisColor;
        }

        if (!_entityManager.HasComponent<ChunkTag>(chunkEntity))
        {
            return PrimaryClusterColor;
        }

        var tag = _entityManager.GetComponentData<ChunkTag>(chunkEntity);
        if (
            !_entityManager.Exists(tag.ClusterEntity)
            || !_entityManager.HasComponent<DestructibleCluster>(tag.ClusterEntity)
        )
        {
            return DebrisColor;
        }

        var cluster = _entityManager.GetComponentData<DestructibleCluster>(tag.ClusterEntity);
        if (cluster.IgnoreAnchors != 0)
        {
            return SubClusterColor;
        }

        if (cluster.Graph.IsCreated && tag.ChunkIndex >= 0 && tag.ChunkIndex < cluster.Graph.Value.Nodes.Length)
        {
            if (cluster.Graph.Value.Nodes[tag.ChunkIndex].IsAnchor != 0)
            {
                return AnchorColor;
            }
        }

        return PrimaryClusterColor;
    }

    private void DestroyClusterEntities(bool deferHandleDisposal)
    {
        if (_world != null && _world.IsCreated)
        {
            if (_queriesCreated)
            {
                _entityManager.DestroyEntity(_clusterQuery);
                _entityManager.DestroyEntity(_requestQuery);
            }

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

        if (_clusterHandle != null)
        {
            if (deferHandleDisposal && _world != null && _world.IsCreated)
            {
                _pendingDisposeHandles.Add(
                    new PendingHandleDisposal
                    {
                        Handle = _clusterHandle,
                        RemainingFixedSteps = DeferredDisposeFixedSteps,
                    }
                );
            }
            else
            {
                _clusterHandle.Dispose();
            }

            _clusterHandle = null;
        }
    }

    private void FlushPendingHandleDisposals(bool forceImmediate)
    {
        for (var i = _pendingDisposeHandles.Count - 1; i >= 0; i--)
        {
            var entry = _pendingDisposeHandles[i];
            entry.RemainingFixedSteps--;
            if (forceImmediate || entry.RemainingFixedSteps <= 0)
            {
                entry.Handle?.Dispose();
                _pendingDisposeHandles.RemoveAt(i);
            }
            else
            {
                _pendingDisposeHandles[i] = entry;
            }
        }
    }

    private void CleanupFloor()
    {
        if (_world != null && _world.IsCreated && _floorEntity != Entity.Null && _entityManager.Exists(_floorEntity))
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

        _queriesCreated = false;
        if (_world != null && _world.IsCreated)
        {
            _clusterQuery.Dispose();
            _requestQuery.Dispose();
            _physicsWorldQuery.Dispose();
        }
    }
}
