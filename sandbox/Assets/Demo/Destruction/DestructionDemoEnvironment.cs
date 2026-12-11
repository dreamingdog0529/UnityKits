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
using UnityKits.Sandbox.DemoCommon;
using Collider = Unity.Physics.Collider;
using Material = UnityEngine.Material;
using PhysicsBoxCollider = Unity.Physics.BoxCollider;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal sealed class DestructionDemoEnvironment : IDisposable
    {
        private const float HalfFactor = 0.5f;
        private const float FullExtentFactor = 2f;

        private struct PendingDisposal
        {
            public RuntimeClusterHandle Handle;
            public List<BlobAssetReference<Collider>> CustomColliders;
            public BlobAssetReference<Collider> SingleCollider;
            public int RemainingFixedSteps;
        }

        private World _world;
        private EntityManager _entityManager;
        private EntityQuery _clusterQuery;
        private EntityQuery _requestQuery;
        private EntityQuery _physicsWorldQuery;
        private bool _queriesCreated;
        private Entity _floorEntity;
        private BlobAssetReference<Collider> _floorCollider;
        private readonly List<PendingDisposal> _pendingDisposals = new List<PendingDisposal>();

        internal bool IsReady => _world != null && _world.IsCreated && _queriesCreated;
        internal EntityManager EntityManager => _entityManager;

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

        internal static Mesh LoadPrimitiveCubeMesh()
        {
            var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var mesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.Destroy(tempCube);
            return mesh;
        }

        internal static void DisposeColliderList(List<BlobAssetReference<Collider>> colliders)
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

        internal bool Initialize()
        {
            if (_queriesCreated)
            {
                return _world != null && _world.IsCreated;
            }

            _world = World.DefaultGameObjectInjectionWorld;
            if (_world == null || !_world.IsCreated)
            {
                return false;
            }

            _entityManager = _world.EntityManager;
            _clusterQuery = _entityManager.CreateEntityQuery(typeof(DestructibleCluster));
            _requestQuery = _entityManager.CreateEntityQuery(typeof(DestructionFieldRequest));
            _physicsWorldQuery = _entityManager.CreateEntityQuery(typeof(PhysicsWorldSingleton));
            _queriesCreated = true;
            return true;
        }

        internal void CompleteAllTrackedJobs()
        {
            if (_world != null && _world.IsCreated)
            {
                _entityManager.CompleteAllTrackedJobs();
            }
        }

        internal void CreateFloorEntity(
            Material floorMaterial,
            Mesh cubeMesh,
            RenderMeshDescription renderMeshDescription
        )
        {
            var floorRenderMeshArray = new RenderMeshArray(new[] { floorMaterial }, new[] { cubeMesh });
            CreateFloorEntity(floorRenderMeshArray, renderMeshDescription);
        }

        internal void CreateFloorEntity(RenderMeshArray renderMeshArray, RenderMeshDescription renderMeshDescription)
        {
            if (!IsReady)
            {
                return;
            }

            var floorHalfExtents = new float3(
                DestructionDemoConstants.FloorHalfExtent,
                DestructionDemoConstants.FloorThickness * HalfFactor,
                DestructionDemoConstants.FloorHalfExtent
            );
            var floorSize = floorHalfExtents * FullExtentFactor;
            var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            _floorCollider = PhysicsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = floorSize,
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                material
            );

            _floorEntity = _entityManager.CreateEntity();
            var floorPos = new float3(0f, -DestructionDemoConstants.FloorThickness * HalfFactor, 0f);
            _entityManager.AddComponentData(_floorEntity, LocalTransform.FromPosition(floorPos));
            _entityManager.AddComponentData(
                _floorEntity,
                new PostTransformMatrix { Value = float4x4.Scale(floorSize.x, floorSize.y, floorSize.z) }
            );
            _entityManager.AddComponentData(
                _floorEntity,
                new LocalToWorld { Value = float4x4.TRS(floorPos, quaternion.identity, floorSize) }
            );
            _entityManager.AddComponentData(_floorEntity, new PhysicsCollider { Value = _floorCollider });
            _entityManager.AddSharedComponent(_floorEntity, new PhysicsWorldIndex());

            RenderMeshUtility.AddComponents(
                _floorEntity,
                _entityManager,
                renderMeshDescription,
                renderMeshArray,
                MaterialMeshInfo.FromRenderMeshArrayIndices(0, 0)
            );
            _entityManager.AddComponentData(
                _floorEntity,
                new URPMaterialPropertyBaseColor { Value = DestructionDemoConstants.FloorColor }
            );
        }

        internal void EnqueueDestructionFieldRequest(in DestructionFieldRequest request)
        {
            if (!IsReady)
            {
                return;
            }

            var requestEntity = _entityManager.CreateEntity();
            _entityManager.AddComponentData(requestEntity, request);
        }

        internal void DestroyClusterAndRequestEntities()
        {
            if (!IsReady)
            {
                return;
            }

            _entityManager.DestroyEntity(_requestQuery);
            _entityManager.DestroyEntity(_clusterQuery);
        }

        internal void CountClusters(out int activeClusterCount, out int subClusterCount)
        {
            activeClusterCount = 0;
            subClusterCount = 0;
            if (!IsReady)
            {
                return;
            }

            using var clusters = _clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
            activeClusterCount = clusters.Length;
            for (var i = 0; i < clusters.Length; i++)
            {
                if (clusters[i].IgnoreAnchors != 0)
                {
                    subClusterCount++;
                }
            }
        }

        internal bool TryResolvePointerBlastPosition(
            float panelWidth,
            float panelHeight,
            float3 fallbackPosition,
            out float3 hitPosition
        )
        {
            if (!DemoPointerInput.TryGetPrimaryPress(out var screenPos))
            {
                hitPosition = default;
                return false;
            }

            var layout = DemoGuiLayout.ComputeCurrentPanelLayout(
                panelWidth,
                panelHeight,
                DestructionDemoConstants.GuiPanelMargin
            );
            if (
                DemoGuiLayout.IsScreenPointInsidePanel(
                    screenPos,
                    Screen.height,
                    layout,
                    DestructionDemoConstants.GuiClickGuardPadding
                )
            )
            {
                hitPosition = default;
                return false;
            }

            var cam = Camera.main;
            if (cam == null)
            {
                hitPosition = default;
                return false;
            }

            var ray = cam.ScreenPointToRay(screenPos);
            hitPosition = ResolveRayTarget(ray, fallbackPosition);
            return true;
        }

        internal float3 ResolveRayTarget(UnityEngine.Ray ray, float3 fallbackPosition)
        {
            if (IsReady && !_physicsWorldQuery.IsEmptyIgnoreFilter)
            {
                var physicsWorld = _physicsWorldQuery.GetSingleton<PhysicsWorldSingleton>();
                var input = new RaycastInput
                {
                    Start = ray.origin,
                    End = ray.origin + ray.direction * DestructionDemoConstants.RaycastDistance,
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

            return fallbackPosition;
        }

        internal void EnqueueDeferredDisposal(
            RuntimeClusterHandle handle,
            List<BlobAssetReference<Collider>> customColliders = null
        )
        {
            // 物理ワールドの次ステップ参照完了後に解放するため遅延破棄キューへ退避
            _pendingDisposals.Add(
                new PendingDisposal
                {
                    Handle = handle,
                    CustomColliders = customColliders,
                    RemainingFixedSteps = DestructionDemoConstants.DeferredDisposeFixedSteps,
                }
            );
        }

        internal void EnqueueDeferredDisposal(BlobAssetReference<Collider> singleCollider)
        {
            if (!singleCollider.IsCreated)
            {
                return;
            }

            _pendingDisposals.Add(
                new PendingDisposal
                {
                    SingleCollider = singleCollider,
                    RemainingFixedSteps = DestructionDemoConstants.DeferredDisposeFixedSteps,
                }
            );
        }

        internal void FlushPendingDisposals(bool forceImmediate)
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

        public void Dispose()
        {
            CompleteAllTrackedJobs();
            FlushPendingDisposals(forceImmediate: true);
            CleanupFloor();
            DisposeQueries();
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
