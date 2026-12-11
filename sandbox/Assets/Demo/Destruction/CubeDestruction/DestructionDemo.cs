using System;
using System.Collections.Generic;
using Unity.Collections;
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
    public sealed class DestructionDemo : MonoBehaviour
    {
        private const int MinGridSize = 2;
        private const int MaxGridSize = 6;
        internal const int SmallGridPreset = 3;
        internal const int MediumGridPreset = 4;
        internal const int LargeGridPreset = 5;
        private const float DefaultChunkSize = 0.8f;
        private const float ChunkVisualGapScale = 0.96f;
        private const float HalfHeightFactor = 0.5f;
        private const float DefaultFieldRadius = 1.6f;
        private const float DefaultFieldStrain = 25f;
        private const float DefaultFieldImpulse = 8f;

        private static readonly float4 AnchorColor = new float4(0.32f, 0.36f, 0.42f, 1f);
        private static readonly float4 PrimaryClusterColor = new float4(0.22f, 0.55f, 0.88f, 1f);
        private static readonly float4 SubClusterColor = new float4(0.95f, 0.58f, 0.16f, 1f);
        private static readonly float4 DebrisColor = new float4(0.88f, 0.28f, 0.25f, 1f);

        [SerializeField]
        private int _gridSize = MediumGridPreset;

        [SerializeField]
        private float _fieldRadius = DefaultFieldRadius;

        [SerializeField]
        private float _fieldStrain = DefaultFieldStrain;

        [SerializeField]
        private float _fieldImpulse = DefaultFieldImpulse;

        private readonly DestructionDemoEnvironment _environment = new DestructionDemoEnvironment();
        private readonly List<Entity> _spawnedChunkEntities = new List<Entity>();
        private RuntimeClusterHandle _clusterHandle;
        private Mesh _cubeMesh;
        private Material _chunkMaterial;
        private RenderMeshArray _renderMeshArray;
        private RenderMeshDescription _renderMeshDescription;
        private int _activeClusterCount;
        private int _subClusterCount;
        private int _activeChunkCount;

        private void Start()
        {
            if (!_environment.Initialize())
            {
                return;
            }

            InitializeRenderingResources();
            _environment.CreateFloorEntity(_renderMeshArray, _renderMeshDescription);
            RebuildCluster(_gridSize);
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
            UpdateChunkColorsAndStats();
        }

        private void OnGUI()
        {
            var command = DestructionDemoGui.Draw(
                _gridSize,
                _activeClusterCount,
                _subClusterCount,
                _activeChunkCount,
                ref _fieldRadius,
                ref _fieldStrain,
                ref _fieldImpulse,
                out var requestedGridSize
            );

            switch (command)
            {
                case DestructionDemoGuiCommand.RebuildGrid:
                    RebuildCluster(requestedGridSize);
                    break;
                case DestructionDemoGuiCommand.BlastCenter:
                    SpawnCenterBlast();
                    break;
                case DestructionDemoGuiCommand.Reset:
                    RebuildCluster(_gridSize);
                    break;
            }
        }

        private void OnDestroy()
        {
            _environment.CompleteAllTrackedJobs();
            DestroyClusterEntities(deferHandleDisposal: false);
            _environment.Dispose();

            if (_chunkMaterial != null)
            {
                Destroy(_chunkMaterial);
                _chunkMaterial = null;
            }
        }

        private void InitializeRenderingResources()
        {
            _cubeMesh = DestructionDemoEnvironment.LoadPrimitiveCubeMesh();
            var shader = DestructionDemoEnvironment.FindLitShader();
            if (shader == null)
            {
                throw new InvalidOperationException("No compatible Lit shader found for cube destruction demo.");
            }

            _chunkMaterial = new Material(shader) { enableInstancing = true };
            _renderMeshArray = new RenderMeshArray(new[] { _chunkMaterial }, new[] { _cubeMesh });
            _renderMeshDescription = new RenderMeshDescription(
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true
            );
        }

        private void RebuildCluster(int size)
        {
            if (!_environment.IsReady)
            {
                return;
            }

            DestroyClusterEntities(deferHandleDisposal: true);
            _gridSize = math.clamp(size, MinGridSize, MaxGridSize);

            var entityManager = _environment.EntityManager;
            var settings = ClusterCreationSettings.Default;
            settings.WorldPosition = GetClusterCenter();
            settings.IsStaticCluster = true;
            settings.CollisionDamageScale = DestructionDemoConstants.CollisionDamageScale;
            settings.MinimumCollisionImpulse = DestructionDemoConstants.MinimumCollisionImpulse;
            settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

            _clusterHandle = DestructionFactory.CreateGridCluster(
                entityManager,
                new int3(_gridSize, _gridSize, _gridSize),
                new float3(DefaultChunkSize),
                settings,
                anchorBottomLayer: true
            );

            var chunkBuffer = entityManager.GetBuffer<ClusterChunkElement>(_clusterHandle.ClusterEntity);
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

                    entityManager.AddComponentData(chunkEntity, new PostTransformMatrix { Value = visualScale });
                    RenderMeshUtility.AddComponents(
                        chunkEntity,
                        entityManager,
                        _renderMeshDescription,
                        _renderMeshArray,
                        MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0)
                    );
                    entityManager.AddComponentData(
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
                RebuildCluster(SmallGridPreset);
            }
            else if (keyboard.digit2Key.wasPressedThisFrame)
            {
                RebuildCluster(MediumGridPreset);
            }
            else if (keyboard.digit3Key.wasPressedThisFrame)
            {
                RebuildCluster(LargeGridPreset);
            }
        }

        private void HandlePointerInput()
        {
            if (
                _environment.TryResolvePointerBlastPosition(
                    DestructionDemoGui.PanelWidth,
                    DestructionDemoGui.PanelHeight,
                    GetClusterCenter(),
                    out var hitPosition
                )
            )
            {
                SpawnSphereRequest(hitPosition);
            }
        }

        private void SpawnCenterBlast()
        {
            SpawnSphereRequest(GetClusterCenter());
        }

        private void SpawnSphereRequest(float3 position)
        {
            var request = DestructionFieldRequest.CreateSphere(position, _fieldRadius, _fieldStrain, _fieldImpulse);
            _environment.EnqueueDestructionFieldRequest(in request);
        }

        private float3 GetClusterCenter()
        {
            return new float3(0f, _gridSize * DefaultChunkSize * HalfHeightFactor, 0f);
        }

        private void UpdateChunkColorsAndStats()
        {
            _environment.CountClusters(out _activeClusterCount, out _subClusterCount);

            var entityManager = _environment.EntityManager;
            var activeChunks = 0;
            for (var i = _spawnedChunkEntities.Count - 1; i >= 0; i--)
            {
                var chunkEntity = _spawnedChunkEntities[i];
                if (!entityManager.Exists(chunkEntity))
                {
                    _spawnedChunkEntities.RemoveAt(i);
                    continue;
                }

                activeChunks++;
                var color = ResolveChunkColor(entityManager, chunkEntity);
                if (entityManager.HasComponent<URPMaterialPropertyBaseColor>(chunkEntity))
                {
                    var current = entityManager.GetComponentData<URPMaterialPropertyBaseColor>(chunkEntity).Value;
                    if (!math.all(current == color))
                    {
                        entityManager.SetComponentData(chunkEntity, new URPMaterialPropertyBaseColor { Value = color });
                    }
                }
            }

            _activeChunkCount = activeChunks;
        }

        private static float4 ResolveChunkColor(EntityManager entityManager, Entity chunkEntity)
        {
            if (!entityManager.HasComponent<Parent>(chunkEntity))
            {
                return DebrisColor;
            }

            if (!entityManager.HasComponent<ChunkTag>(chunkEntity))
            {
                return PrimaryClusterColor;
            }

            var tag = entityManager.GetComponentData<ChunkTag>(chunkEntity);
            if (
                !entityManager.Exists(tag.ClusterEntity)
                || !entityManager.HasComponent<DestructibleCluster>(tag.ClusterEntity)
            )
            {
                return DebrisColor;
            }

            var cluster = entityManager.GetComponentData<DestructibleCluster>(tag.ClusterEntity);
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
            if (_environment.IsReady)
            {
                _environment.CompleteAllTrackedJobs();
                _environment.DestroyClusterAndRequestEntities();

                var entityManager = _environment.EntityManager;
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

            if (_clusterHandle != null)
            {
                if (deferHandleDisposal && _environment.IsReady)
                {
                    _environment.EnqueueDeferredDisposal(_clusterHandle);
                }
                else
                {
                    _clusterHandle.Dispose();
                }

                _clusterHandle = null;
            }
        }
    }
}
