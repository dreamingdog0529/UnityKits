using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityKits.Movement.Core;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCapsuleCollider = Unity.Physics.CapsuleCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsConvexCollider = Unity.Physics.ConvexCollider;
using DotsMaterial = Unity.Physics.Material;
using DotsMeshCollider = Unity.Physics.MeshCollider;
using DotsSphereCollider = Unity.Physics.SphereCollider;
using DotsTerrainCollider = Unity.Physics.TerrainCollider;

namespace UnityKits.Movement.PhysXBridge
{
    /// <summary>
    /// シーン内の PhysX コライダーを Unity Physics ワールドへ自動ミラーリングする移行支援コンポーネント。
    /// </summary>
    public sealed class PhysXWorldMirror : MonoBehaviour
    {
        [SerializeField]
        private bool _syncFixedTimestep = true;

        private void OnEnable()
        {
            if (_syncFixedTimestep && World.DefaultGameObjectInjectionWorld != null)
            {
                MovementFixedStepSync.SyncToUnityFixedDeltaTime(World.DefaultGameObjectInjectionWorld, Time.fixedDeltaTime);
            }

            PhysXWorldMirrorService.MarkDirty();
        }

        private void FixedUpdate()
        {
            PhysXWorldMirrorService.SyncIfNeeded(Time.fixedDeltaTime);
        }

        public static void MarkDirty()
        {
            PhysXWorldMirrorService.MarkDirty();
        }

        public static void RegisterCollider(UnityEngine.Collider collider)
        {
            PhysXWorldMirrorService.Instance.RegisterCollider(collider);
        }

        public static void UnregisterCollider(UnityEngine.Collider collider)
        {
            PhysXWorldMirrorService.Instance.UnregisterCollider(collider);
        }
    }

    internal sealed class PhysXWorldMirrorService : IDisposable
    {
        private sealed class MirroredEntry
        {
            public EntityId ObjectId;
            public UnityEngine.Collider Collider;
            public Entity Entity;
            public BlobAssetReference<DotsCollider> OwnedBlob;
            public float3 LastPosition;
            public quaternion LastRotation;
            public float3 LastScale;
            public float LastHeight;
            public float LastRadius;
            public float3 LastBoxSize;
            public int LastLayer;
            public bool SeenThisScan;
        }

        private static PhysXWorldMirrorService s_Instance;

        private World _world;
        private EntityQuery _physicsWorldQuery;
        private readonly Dictionary<EntityId, MirroredEntry> _entriesByColliderId = new Dictionary<EntityId, MirroredEntry>(128);
        private readonly Dictionary<Entity, UnityEngine.Collider> _colliderByEntity = new Dictionary<Entity, UnityEngine.Collider>(128);
        private readonly List<EntityId> _staleIds = new List<EntityId>(32);
        private int _lastScanFrame = -1;
        private float _lastScanFixedTime = -1f;
        private bool _dirty = true;
        private double _elapsedTime;
        private bool _worldBuilt;

        public static PhysXWorldMirrorService Instance
        {
            get
            {
                if (s_Instance == null || s_Instance._world == null || !s_Instance._world.IsCreated)
                {
                    s_Instance = new PhysXWorldMirrorService();
                }

                return s_Instance;
            }
        }

        public static void MarkDirty()
        {
            if (s_Instance != null)
            {
                s_Instance._dirty = true;
            }
        }

        public static void SyncIfNeeded(float dt)
        {
            Instance.EnsureSynced(dt);
        }

        public static void Reset()
        {
            if (s_Instance != null)
            {
                s_Instance.Dispose();
                s_Instance = null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            Reset();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => MarkDirty();

        private static void OnSceneUnloaded(Scene scene) => MarkDirty();

        private PhysXWorldMirrorService()
        {
            _world = new World("UnityKits.Movement.PhysXMirrorWorld");
            _world.GetOrCreateSystem<BuildPhysicsWorld>();
            _world.EntityManager.CreateSingleton(PhysicsStep.Default);
            _physicsWorldQuery = _world.EntityManager.CreateEntityQuery(typeof(PhysicsWorldSingleton));
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        public World World => _world;

        public bool TryGetCollider(Entity entity, out UnityEngine.Collider collider)
        {
            return _colliderByEntity.TryGetValue(entity, out collider) && collider != null;
        }

        public bool TryGetEntity(UnityEngine.Collider collider, out Entity entity)
        {
            if (collider != null && _entriesByColliderId.TryGetValue(collider.GetEntityId(), out var entry))
            {
                entity = entry.Entity;
                return true;
            }

            entity = Entity.Null;
            return false;
        }

        public CollisionWorld GetCollisionWorld(float dt)
        {
            EnsureSynced(dt);
            return _physicsWorldQuery.GetSingleton<PhysicsWorldSingleton>().CollisionWorld;
        }

        public void RegisterCollider(UnityEngine.Collider col)
        {
            if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
            {
                return;
            }

            var em = _world.EntityManager;
            if (UpsertCollider(em, col))
            {
                RebuildPhysicsWorld(0.02f);
            }
        }

        public void UnregisterCollider(UnityEngine.Collider col)
        {
            if (col == null)
            {
                return;
            }

            var id = col.GetEntityId();
            if (_entriesByColliderId.TryGetValue(id, out var entry))
            {
                RemoveEntry(_world.EntityManager, id, entry);
                RebuildPhysicsWorld(0.02f);
            }
        }

        public void EnsureSynced(float dt)
        {
            var frame = Time.frameCount;
            var fixedTime = Time.fixedTime;
            if (!_dirty && _worldBuilt && frame == _lastScanFrame && fixedTime == _lastScanFixedTime)
            {
                return;
            }

            _lastScanFrame = frame;
            _lastScanFixedTime = fixedTime;

            if (_dirty || !_worldBuilt)
            {
                _dirty = false;
                FullScanAndSync(dt);
                return;
            }

            SyncTrackedEntries(dt);
        }

        internal void SyncTrackedEntries(float dt)
        {
            var em = _world.EntityManager;
            var anyChanged = !_worldBuilt;
            _staleIds.Clear();

            foreach (var kv in _entriesByColliderId)
            {
                var entry = kv.Value;
                var col = entry.Collider;
                if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                {
                    _staleIds.Add(kv.Key);
                    continue;
                }

                var t = col.transform;
                var hasBody = col.attachedRigidbody != null;
                if (hasBody || t.hasChanged)
                {
                    if (SyncExistingEntry(em, entry, col))
                    {
                        anyChanged = true;
                    }

                    t.hasChanged = false;
                }
            }

            if (_staleIds.Count > 0)
            {
                for (var i = 0; i < _staleIds.Count; i++)
                {
                    var staleId = _staleIds[i];
                    if (_entriesByColliderId.TryGetValue(staleId, out var entry))
                    {
                        RemoveEntry(em, staleId, entry);
                    }
                }

                _staleIds.Clear();
                anyChanged = true;
            }

            if (anyChanged)
            {
                RebuildPhysicsWorld(dt);
            }
        }

        private void FullScanAndSync(float dt)
        {
            var em = _world.EntityManager;
            var anyChanged = !_worldBuilt;

            foreach (var kv in _entriesByColliderId)
            {
                kv.Value.SeenThisScan = false;
            }

            var colliders = UnityEngine.Object.FindObjectsByType<UnityEngine.Collider>(FindObjectsInactive.Exclude);
            for (var i = 0; i < colliders.Length; i++)
            {
                var col = colliders[i];
                if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (UpsertCollider(em, col))
                {
                    anyChanged = true;
                }
            }

            _staleIds.Clear();
            foreach (var kv in _entriesByColliderId)
            {
                if (!kv.Value.SeenThisScan)
                {
                    _staleIds.Add(kv.Key);
                }
            }

            if (_staleIds.Count > 0)
            {
                for (var i = 0; i < _staleIds.Count; i++)
                {
                    var staleId = _staleIds[i];
                    var entry = _entriesByColliderId[staleId];
                    RemoveEntry(em, staleId, entry);
                }

                _staleIds.Clear();
                anyChanged = true;
            }

            if (anyChanged)
            {
                RebuildPhysicsWorld(dt);
            }
        }

        private bool UpsertCollider(EntityManager em, UnityEngine.Collider col)
        {
            var id = col.GetEntityId();
            if (_entriesByColliderId.TryGetValue(id, out var entry))
            {
                entry.SeenThisScan = true;
                var changed = SyncExistingEntry(em, entry, col);
                col.transform.hasChanged = false;
                return changed;
            }

            var pose = GetWorldPose(col);
            var scale = (float3)col.transform.lossyScale;
            var layer = col.gameObject.layer;
            var blob = BuildBlob(col, scale, layer);
            if (!blob.IsCreated)
            {
                return false;
            }

            var entity = em.CreateEntity();
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pose.pos, pose.rot));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.TRS(pose.pos, pose.rot, new float3(1f)) });
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());

            var newEntry = new MirroredEntry
            {
                ObjectId = id,
                Collider = col,
                Entity = entity,
                OwnedBlob = blob,
                LastPosition = pose.pos,
                LastRotation = pose.rot,
                SeenThisScan = true,
            };
            CaptureDimensions(newEntry, col, scale, layer);
            _entriesByColliderId.Add(id, newEntry);
            _colliderByEntity[entity] = col;
            col.transform.hasChanged = false;
            return true;
        }

        private static bool SyncExistingEntry(EntityManager em, MirroredEntry entry, UnityEngine.Collider col)
        {
            var anyChanged = false;
            var pose = GetWorldPose(col);
            var scale = (float3)col.transform.lossyScale;
            var layer = col.gameObject.layer;

            if (NeedsRebuild(entry, col, scale, layer))
            {
                var newBlob = BuildBlob(col, scale, layer);
                if (newBlob.IsCreated)
                {
                    if (entry.OwnedBlob.IsCreated)
                    {
                        entry.OwnedBlob.Dispose();
                    }

                    entry.OwnedBlob = newBlob;
                    em.SetComponentData(entry.Entity, new PhysicsCollider { Value = newBlob });
                    CaptureDimensions(entry, col, scale, layer);
                    anyChanged = true;
                }
            }

            if (!pose.pos.Equals(entry.LastPosition) || !pose.rot.value.Equals(entry.LastRotation.value))
            {
                entry.LastPosition = pose.pos;
                entry.LastRotation = pose.rot;
                em.SetComponentData(entry.Entity, LocalTransform.FromPositionRotation(pose.pos, pose.rot));
                em.SetComponentData(entry.Entity, new LocalToWorld { Value = float4x4.TRS(pose.pos, pose.rot, new float3(1f)) });
                anyChanged = true;
            }

            return anyChanged;
        }

        private void RemoveEntry(EntityManager em, EntityId id, MirroredEntry entry)
        {
            _entriesByColliderId.Remove(id);
            _colliderByEntity.Remove(entry.Entity);
            if (em.Exists(entry.Entity))
            {
                em.DestroyEntity(entry.Entity);
            }

            if (entry.OwnedBlob.IsCreated)
            {
                entry.OwnedBlob.Dispose();
            }
        }

        private void RebuildPhysicsWorld(float dt)
        {
            var em = _world.EntityManager;
            _elapsedTime += dt > 0f ? dt : 0.02f;
            _world.SetTime(new TimeData(_elapsedTime, dt > 0f ? dt : 0.02f));
            _world.GetExistingSystem<BuildPhysicsWorld>().Update(_world.Unmanaged);
            em.CompleteAllTrackedJobs();
            _worldBuilt = true;
        }

        private static (float3 pos, quaternion rot) GetWorldPose(UnityEngine.Collider col)
        {
            var body = col.attachedRigidbody;
            if (body != null && body.gameObject == col.gameObject)
            {
                return (body.position, body.rotation);
            }

            var t = col.transform;
            return (t.position, t.rotation);
        }

        private static bool NeedsRebuild(MirroredEntry entry, UnityEngine.Collider col, float3 scale, int layer)
        {
            if (entry.LastLayer != layer || math.any(math.abs(entry.LastScale - scale) > 1e-4f))
            {
                return true;
            }

            switch (col)
            {
                case UnityEngine.BoxCollider box:
                    return math.any(math.abs(entry.LastBoxSize - (float3)box.size) > 1e-4f);
                case UnityEngine.SphereCollider sphere:
                    return math.abs(entry.LastRadius - sphere.radius) > 1e-4f;
                case UnityEngine.CapsuleCollider capsule:
                    return math.abs(entry.LastRadius - capsule.radius) > 1e-4f || math.abs(entry.LastHeight - capsule.height) > 1e-4f;
                default:
                    return false;
            }
        }

        private static void CaptureDimensions(MirroredEntry entry, UnityEngine.Collider col, float3 scale, int layer)
        {
            entry.LastScale = scale;
            entry.LastLayer = layer;
            switch (col)
            {
                case UnityEngine.BoxCollider box:
                    entry.LastBoxSize = box.size;
                    break;
                case UnityEngine.SphereCollider sphere:
                    entry.LastRadius = sphere.radius;
                    break;
                case UnityEngine.CapsuleCollider capsule:
                    entry.LastRadius = capsule.radius;
                    entry.LastHeight = capsule.height;
                    break;
            }
        }

        private static BlobAssetReference<DotsCollider> BuildBlob(UnityEngine.Collider col, float3 lossyScale, int layer)
        {
            var filter = new CollisionFilter
            {
                BelongsTo = 1u << (layer & 31),
                CollidesWith = ~0u,
                GroupIndex = 0,
            };
            var absScale = math.abs(lossyScale);

            switch (col)
            {
                case UnityEngine.BoxCollider box:
                {
                    var size = math.max(new float3(0.001f), (float3)box.size * absScale);
                    var center = (float3)box.center * lossyScale;
                    return DotsBoxCollider.Create(
                        new BoxGeometry
                        {
                            Center = center,
                            Orientation = quaternion.identity,
                            Size = size,
                            BevelRadius = 0f,
                        },
                        filter,
                        DotsMaterial.Default
                    );
                }
                case UnityEngine.SphereCollider sphere:
                {
                    var maxScale = math.max(absScale.x, math.max(absScale.y, absScale.z));
                    var radius = math.max(0.001f, sphere.radius * maxScale);
                    var center = (float3)sphere.center * lossyScale;
                    return DotsSphereCollider.Create(new SphereGeometry { Center = center, Radius = radius }, filter, DotsMaterial.Default);
                }
                case UnityEngine.CapsuleCollider capsule:
                {
                    var center = (float3)capsule.center * lossyScale;
                    float axisScale;
                    float radialScale;
                    float3 axis;
                    switch (capsule.direction)
                    {
                        case 0:
                            axisScale = absScale.x;
                            radialScale = math.max(absScale.y, absScale.z);
                            axis = new float3(1f, 0f, 0f);
                            break;
                        case 2:
                            axisScale = absScale.z;
                            radialScale = math.max(absScale.x, absScale.y);
                            axis = new float3(0f, 0f, 1f);
                            break;
                        default:
                            axisScale = absScale.y;
                            radialScale = math.max(absScale.x, absScale.z);
                            axis = new float3(0f, 1f, 0f);
                            break;
                    }

                    var radius = math.max(0.001f, capsule.radius * radialScale);
                    var height = math.max(radius * 2f, capsule.height * axisScale);
                    var halfSeg = math.max(0f, height * 0.5f - radius);
                    return DotsCapsuleCollider.Create(
                        new CapsuleGeometry
                        {
                            Vertex0 = center - axis * halfSeg,
                            Vertex1 = center + axis * halfSeg,
                            Radius = radius,
                        },
                        filter,
                        DotsMaterial.Default
                    );
                }
                case UnityEngine.MeshCollider meshCol when meshCol.sharedMesh != null && meshCol.sharedMesh.vertexCount > 0:
                {
                    var mesh = meshCol.sharedMesh;
                    var srcVerts = mesh.vertices;
                    var verts = new NativeArray<float3>(srcVerts.Length, Allocator.Temp);
                    try
                    {
                        for (var i = 0; i < srcVerts.Length; i++)
                        {
                            verts[i] = (float3)srcVerts[i] * lossyScale;
                        }

                        if (meshCol.convex)
                        {
                            return DotsConvexCollider.Create(verts, ConvexHullGenerationParameters.Default, filter, DotsMaterial.Default);
                        }

                        var srcTris = mesh.triangles;
                        var triCount = srcTris.Length / 3;
                        if (triCount <= 0)
                        {
                            return default;
                        }

                        var tris = new NativeArray<int3>(triCount, Allocator.Temp);
                        try
                        {
                            for (var i = 0; i < triCount; i++)
                            {
                                tris[i] = new int3(srcTris[i * 3], srcTris[i * 3 + 1], srcTris[i * 3 + 2]);
                            }

                            return DotsMeshCollider.Create(verts, tris, filter, DotsMaterial.Default);
                        }
                        finally
                        {
                            tris.Dispose();
                        }
                    }
                    finally
                    {
                        verts.Dispose();
                    }
                }
                case UnityEngine.TerrainCollider terrainCol when terrainCol.terrainData != null:
                {
                    var data = terrainCol.terrainData;
                    var res = data.heightmapResolution;
                    var rawHeights = data.GetHeights(0, 0, res, res);
                    var heights = new NativeArray<float>(res * res, Allocator.Temp);
                    try
                    {
                        for (var z = 0; z < res; z++)
                        {
                            for (var x = 0; x < res; x++)
                            {
                                heights[x + z * res] = rawHeights[z, x];
                            }
                        }

                        var terrainScale = new float3(data.size.x / math.max(1, res - 1), data.size.y, data.size.z / math.max(1, res - 1));
                        return DotsTerrainCollider.Create(heights, new int2(res, res), terrainScale, DotsTerrainCollider.CollisionMethod.Triangles, filter);
                    }
                    finally
                    {
                        heights.Dispose();
                    }
                }
                default:
                    return default;
            }
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;

            foreach (var kv in _entriesByColliderId)
            {
                if (kv.Value.OwnedBlob.IsCreated)
                {
                    kv.Value.OwnedBlob.Dispose();
                }
            }

            _entriesByColliderId.Clear();
            _colliderByEntity.Clear();
            _staleIds.Clear();

            if (_world != null && _world.IsCreated)
            {
                _world.Dispose();
            }

            _world = null;
            _worldBuilt = false;
        }
    }
}
