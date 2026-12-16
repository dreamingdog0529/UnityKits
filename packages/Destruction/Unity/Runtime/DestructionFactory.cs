using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;

namespace UnityKits.Destruction
{
    public struct ClusterCreationSettings
    {
        public float3 WorldPosition;
        public quaternion WorldRotation;
        public bool IsStaticCluster;
        public float ProximityTolerance;
        public float DefaultConnectionStrength;
        public float CollisionDamageScale;
        public float MinimumCollisionImpulse;
        public float DebrisMaxLifetime;
        public float DebrisSleepSpeedThreshold;
        public float DebrisSleepAngularSpeedThreshold;
        public float DebrisSleepDuration;
        public DebrisRestBehavior DebrisRestBehavior;

        public static ClusterCreationSettings Default =>
            new ClusterCreationSettings
            {
                WorldPosition = float3.zero,
                WorldRotation = quaternion.identity,
                IsStaticCluster = true,
                ProximityTolerance = DestructionConstants.DefaultProximityTolerance,
                DefaultConnectionStrength = DestructionConstants.DefaultConnectionStrength,
                CollisionDamageScale = DestructionConstants.DefaultCollisionDamageScale,
                MinimumCollisionImpulse = DestructionConstants.DefaultMinimumCollisionImpulse,
                DebrisMaxLifetime = DestructionConstants.DefaultDebrisMaxLifetime,
                DebrisSleepSpeedThreshold = DestructionConstants.DefaultDebrisSleepSpeedThreshold,
                DebrisSleepAngularSpeedThreshold = DestructionConstants.DefaultDebrisSleepAngularSpeedThreshold,
                DebrisSleepDuration = DestructionConstants.DefaultDebrisSleepDuration,
                DebrisRestBehavior = DebrisRestBehavior.MakeStatic,
            };
    }

    internal sealed class ClusterBlobOwnershipRecord
    {
        private readonly object _sync = new object();
        private readonly World _world;
        private readonly List<BlobAssetReference<Collider>> _ownedColliders;
        private Entity[] _trackedEntities;
        private BlobAssetReference<DestructibleGraphBlob> _graphBlob;

        internal World World => _world;

        internal int OwnedColliderCount
        {
            get
            {
                lock (_sync)
                {
                    return _ownedColliders.Count;
                }
            }
        }

        internal int RemainingBlobCount
        {
            get
            {
                lock (_sync)
                {
                    var count = _graphBlob.IsCreated ? 1 : 0;
                    for (var i = 0; i < _ownedColliders.Count; i++)
                    {
                        if (_ownedColliders[i].IsCreated)
                        {
                            count++;
                        }
                    }

                    return count;
                }
            }
        }

        internal bool IsReleased
        {
            get
            {
                lock (_sync)
                {
                    if (_graphBlob.IsCreated)
                    {
                        return false;
                    }

                    for (var i = 0; i < _ownedColliders.Count; i++)
                    {
                        if (_ownedColliders[i].IsCreated)
                        {
                            return false;
                        }
                    }

                    return true;
                }
            }
        }

        internal ClusterBlobOwnershipRecord(
            World world,
            Entity[] trackedEntities,
            BlobAssetReference<DestructibleGraphBlob> graphBlob,
            List<BlobAssetReference<Collider>> ownedColliders
        )
        {
            _world = world;
            _trackedEntities = trackedEntities ?? Array.Empty<Entity>();
            _graphBlob = graphBlob;
            _ownedColliders = new List<BlobAssetReference<Collider>>();
            if (ownedColliders != null)
            {
                for (var i = 0; i < ownedColliders.Count; i++)
                {
                    if (ownedColliders[i].IsCreated)
                    {
                        _ownedColliders.Add(ownedColliders[i]);
                    }
                }
            }
        }

        internal void ClearTrackedEntities()
        {
            lock (_sync)
            {
                _trackedEntities = Array.Empty<Entity>();
            }
        }

        internal void DestroyReferencingEntities()
        {
            lock (_sync)
            {
                if (_world == null || !_world.IsCreated)
                {
                    _trackedEntities = Array.Empty<Entity>();
                    return;
                }

                var em = _world.EntityManager;
                em.CompleteAllTrackedJobs();

                if (_graphBlob.IsCreated)
                {
                    using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
                    if (!clusterQuery.IsEmpty)
                    {
                        using var clusterEntities = clusterQuery.ToEntityArray(Allocator.Temp);
                        using var clusterData = clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
                        for (var i = 0; i < clusterEntities.Length; i++)
                        {
                            if (clusterData[i].Graph == _graphBlob)
                            {
                                DestroyEntityComponentsAndEntity(em, clusterEntities[i]);
                            }
                        }
                    }
                }

                for (var i = _trackedEntities.Length - 1; i >= 0; i--)
                {
                    var entity = _trackedEntities[i];
                    if (entity != Entity.Null && em.Exists(entity))
                    {
                        DestroyEntityComponentsAndEntity(em, entity);
                    }
                }

                if (HasLiveReferencingEntitiesLocked(em))
                {
                    throw new InvalidOperationException(
                        "Failed to destroy one or more cluster entities referencing owned blobs."
                    );
                }

                _trackedEntities = Array.Empty<Entity>();
            }
        }

        internal bool TryDisposeIfSafe(out List<Exception> errors)
        {
            errors = null;

            lock (_sync)
            {
                if (IsReleasedLocked())
                {
                    _ownedColliders.Clear();
                    return true;
                }

                if (_world != null && _world.IsCreated)
                {
                    var em = _world.EntityManager;
                    em.CompleteAllTrackedJobs();
                    if (HasLiveReferencingEntitiesLocked(em))
                    {
                        return false;
                    }
                }

                DisposeAllBlobsLocked(out errors);
                return true;
            }
        }

        private bool IsReleasedLocked()
        {
            if (_graphBlob.IsCreated)
            {
                return false;
            }

            for (var i = 0; i < _ownedColliders.Count; i++)
            {
                if (_ownedColliders[i].IsCreated)
                {
                    return false;
                }
            }

            return true;
        }

        private bool HasLiveReferencingEntitiesLocked(EntityManager em)
        {
            for (var i = 0; i < _trackedEntities.Length; i++)
            {
                if (IsEntityReferencingClusterBlobs(em, _trackedEntities[i]))
                {
                    return true;
                }
            }

            if (_graphBlob.IsCreated)
            {
                using var clusterQuery = em.CreateEntityQuery(ComponentType.ReadOnly<DestructibleCluster>());
                if (!clusterQuery.IsEmpty)
                {
                    using var clusterData = clusterQuery.ToComponentDataArray<DestructibleCluster>(Allocator.Temp);
                    for (var i = 0; i < clusterData.Length; i++)
                    {
                        if (clusterData[i].Graph == _graphBlob)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private void DisposeAllBlobsLocked(out List<Exception> errors)
        {
            errors = null;

            if (_graphBlob.IsCreated)
            {
                try
                {
                    _graphBlob.Dispose();
                    _graphBlob = default;
                }
                catch (Exception ex)
                {
                    if (!_graphBlob.IsCreated)
                    {
                        _graphBlob = default;
                    }

                    errors ??= new List<Exception>();
                    errors.Add(ex);
                }
            }

            for (var i = _ownedColliders.Count - 1; i >= 0; i--)
            {
                var collider = _ownedColliders[i];
                if (!collider.IsCreated)
                {
                    _ownedColliders.RemoveAt(i);
                    continue;
                }

                try
                {
                    collider.Dispose();
                    _ownedColliders.RemoveAt(i);
                }
                catch (Exception ex)
                {
                    if (!collider.IsCreated)
                    {
                        _ownedColliders.RemoveAt(i);
                    }

                    errors ??= new List<Exception>();
                    errors.Add(ex);
                }
            }
        }

        internal static void DestroyEntityComponentsAndEntity(EntityManager em, Entity entity)
        {
            if (entity == Entity.Null || !em.Exists(entity))
            {
                return;
            }

            if (em.HasComponent<PhysicsCollider>(entity))
            {
                em.RemoveComponent<PhysicsCollider>(entity);
            }

            if (em.HasComponent<Parent>(entity))
            {
                em.RemoveComponent<Parent>(entity);
            }

            if (em.HasComponent<DestructibleCluster>(entity))
            {
                em.RemoveComponent<DestructibleCluster>(entity);
            }

            if (em.HasComponent<ClusterChunkElement>(entity))
            {
                em.RemoveComponent<ClusterChunkElement>(entity);
            }

            em.DestroyEntity(entity);
        }

        private static bool IsEntityReferencingClusterBlobs(EntityManager em, Entity entity)
        {
            if (entity == Entity.Null || !em.Exists(entity))
            {
                return false;
            }

            // Cleanup-only stubs left by RuntimeColliderCleanup do not reference factory-owned blobs.
            return em.HasComponent<PhysicsCollider>(entity)
                || em.HasComponent<DestructibleCluster>(entity)
                || em.HasComponent<ClusterChunkElement>(entity)
                || em.HasComponent<ChunkTag>(entity);
        }
    }

    internal static partial class ClusterOwnershipRegistry
    {
        private static readonly object _lock = new object();
        private static readonly List<ClusterBlobOwnershipRecord> _pendingRecords =
            new List<ClusterBlobOwnershipRecord>();
        private static bool _quittingHookRegistered;

        internal static int PendingRecordCount
        {
            get
            {
                lock (_lock)
                {
                    return _pendingRecords.Count;
                }
            }
        }

        internal static int PendingBlobCount
        {
            get
            {
                lock (_lock)
                {
                    var total = 0;
                    for (var i = 0; i < _pendingRecords.Count; i++)
                    {
                        total += _pendingRecords[i].RemainingBlobCount;
                    }

                    return total;
                }
            }
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitializeOnSubsystemRegistration()
        {
            ReclaimPending(suppressErrors: true);
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnEnteringPlayMode]
        private static void ResetOnEnteringPlayMode()
        {
            ReclaimPending(suppressErrors: true);
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            ReclaimPending(suppressErrors: true);
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            ReclaimPending(suppressErrors: true);
            lock (_lock)
            {
                if (_quittingHookRegistered)
                {
                    UnityEngine.Application.quitting -= HandleApplicationQuitting;
                    _quittingHookRegistered = false;
                }
            }
        }

        private static void HandleApplicationQuitting()
        {
            ReclaimPending(suppressErrors: true);
        }

        private static void EnsureQuittingHookRegistered()
        {
            lock (_lock)
            {
                EnsureQuittingHookRegisteredLocked();
            }
        }

        private static void EnsureQuittingHookRegisteredLocked()
        {
            if (!_quittingHookRegistered)
            {
                _quittingHookRegistered = true;
                UnityEngine.Application.quitting += HandleApplicationQuitting;
            }
        }

        internal static void RegisterPending(ClusterBlobOwnershipRecord record)
        {
            if (record == null || record.IsReleased)
            {
                return;
            }

            lock (_lock)
            {
                EnsureQuittingHookRegisteredLocked();
                for (var i = 0; i < _pendingRecords.Count; i++)
                {
                    if (ReferenceEquals(_pendingRecords[i], record))
                    {
                        return;
                    }
                }

                _pendingRecords.Add(record);
            }
        }

        internal static bool Contains(ClusterBlobOwnershipRecord record)
        {
            if (record == null)
            {
                return false;
            }

            lock (_lock)
            {
                for (var i = 0; i < _pendingRecords.Count; i++)
                {
                    if (ReferenceEquals(_pendingRecords[i], record))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        internal static void RemoveIfReleased(ClusterBlobOwnershipRecord record)
        {
            if (record == null || !record.IsReleased)
            {
                return;
            }

            lock (_lock)
            {
                for (var i = _pendingRecords.Count - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(_pendingRecords[i], record))
                    {
                        _pendingRecords.RemoveAt(i);
                        return;
                    }
                }
            }
        }

        internal static int ReclaimPending(bool suppressErrors)
        {
            ClusterBlobOwnershipRecord[] snapshot;
            lock (_lock)
            {
                if (_pendingRecords.Count == 0)
                {
                    return 0;
                }

                snapshot = _pendingRecords.ToArray();
            }

            var reclaimedCount = 0;
            List<Exception> allErrors = null;

            for (var i = 0; i < snapshot.Length; i++)
            {
                var record = snapshot[i];
                try
                {
                    if (record.TryDisposeIfSafe(out var recordErrors))
                    {
                        if (record.IsReleased)
                        {
                            RemoveIfReleased(record);
                            reclaimedCount++;
                        }

                        if (recordErrors != null && recordErrors.Count > 0)
                        {
                            allErrors ??= new List<Exception>();
                            allErrors.AddRange(recordErrors);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (record.IsReleased)
                    {
                        RemoveIfReleased(record);
                    }

                    allErrors ??= new List<Exception>();
                    allErrors.Add(ex);
                }
            }

            if (!suppressErrors && allErrors != null && allErrors.Count > 0)
            {
                ThrowDisposalErrors(allErrors);
            }

            return reclaimedCount;
        }

        internal static void ThrowDisposalErrors(List<Exception> errors)
        {
            if (errors == null || errors.Count == 0)
            {
                return;
            }

            if (errors.Count == 1)
            {
                throw errors[0];
            }

            throw new AggregateException(
                "One or more errors occurred while disposing owned destruction cluster blobs.",
                errors
            );
        }
    }

    public sealed class RuntimeClusterHandle : IDisposable
    {
        private readonly ClusterBlobOwnershipRecord _record;

        public Entity ClusterEntity { get; }
        public World World => _record.World;
        public bool IsDefaultWorld => World != null && ReferenceEquals(World, World.DefaultGameObjectInjectionWorld);
        public bool IsDisposed => _record.IsReleased;
        public bool IsPendingReclamation => !_record.IsReleased && ClusterOwnershipRegistry.Contains(_record);
        internal int OwnedColliderCount => _record.OwnedColliderCount;

        internal RuntimeClusterHandle(Entity clusterEntity, ClusterBlobOwnershipRecord record)
        {
            ClusterEntity = clusterEntity;
            _record = record;
        }

        public bool TryDispose()
        {
            if (_record.IsReleased)
            {
                ClusterOwnershipRegistry.RemoveIfReleased(_record);
                return true;
            }

            if (!_record.TryDisposeIfSafe(out var errors))
            {
                return false;
            }

            if (_record.IsReleased)
            {
                ClusterOwnershipRegistry.RemoveIfReleased(_record);
            }
            else
            {
                ClusterOwnershipRegistry.RegisterPending(_record);
            }

            if (errors != null && errors.Count > 0)
            {
                ClusterOwnershipRegistry.ThrowDisposalErrors(errors);
            }

            return _record.IsReleased;
        }

        public bool DestroyEntitiesAndDispose()
        {
            if (_record.IsReleased)
            {
                ClusterOwnershipRegistry.RemoveIfReleased(_record);
                return true;
            }

            try
            {
                _record.DestroyReferencingEntities();
            }
            catch
            {
                ClusterOwnershipRegistry.RegisterPending(_record);
                throw;
            }

            if (!_record.TryDisposeIfSafe(out var errors))
            {
                ClusterOwnershipRegistry.RegisterPending(_record);
                return false;
            }

            if (_record.IsReleased)
            {
                ClusterOwnershipRegistry.RemoveIfReleased(_record);
            }
            else
            {
                ClusterOwnershipRegistry.RegisterPending(_record);
            }

            if (errors != null && errors.Count > 0)
            {
                ClusterOwnershipRegistry.ThrowDisposalErrors(errors);
            }

            return _record.IsReleased;
        }

        public void Dispose()
        {
            if (_record.IsReleased)
            {
                ClusterOwnershipRegistry.RemoveIfReleased(_record);
                return;
            }

            if (_record.TryDisposeIfSafe(out var errors))
            {
                if (_record.IsReleased)
                {
                    ClusterOwnershipRegistry.RemoveIfReleased(_record);
                }
                else
                {
                    ClusterOwnershipRegistry.RegisterPending(_record);
                }

                if (errors != null && errors.Count > 0)
                {
                    ClusterOwnershipRegistry.ThrowDisposalErrors(errors);
                }

                return;
            }

            // Retain ownership in the single pending registry rather than freeing blobs still referenced by live entities.
            ClusterOwnershipRegistry.RegisterPending(_record);
        }
    }

    internal enum ClusterCreationFaultPoint
    {
        AfterChunkEntityCreated,
        AfterCompoundColliderCreated,
        AfterPhysicsColliderAdded,
    }

    public static class DestructionFactory
    {
        public static int PendingReclamationCount => ClusterOwnershipRegistry.PendingRecordCount;
        internal static int PendingBlobCount => ClusterOwnershipRegistry.PendingBlobCount;

        public static int ReclaimPendingBlobs()
        {
            return ClusterOwnershipRegistry.ReclaimPending(suppressErrors: false);
        }

        public static RuntimeClusterHandle CreateCluster(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings
        )
        {
            return CreateClusterInternal(
                entityManager,
                chunks,
                settings,
                default,
                ownsSharedCollider: false,
                faultInjector: null
            );
        }

        internal static RuntimeClusterHandle CreateCluster(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            return CreateClusterInternal(
                entityManager,
                chunks,
                settings,
                default,
                ownsSharedCollider: false,
                faultInjector: faultInjector
            );
        }

        public static RuntimeClusterHandle CreateGridCluster(
            EntityManager entityManager,
            int3 dimensions,
            float3 chunkSize,
            ClusterCreationSettings settings,
            bool anchorBottomLayer = true,
            float chunkMass = DestructionConstants.DefaultChunkMass,
            float strainThreshold = DestructionConstants.DefaultStrainThreshold
        )
        {
            return CreateGridCluster(
                entityManager,
                dimensions,
                chunkSize,
                settings,
                anchorBottomLayer,
                chunkMass,
                strainThreshold,
                faultInjector: null
            );
        }

        internal static RuntimeClusterHandle CreateGridCluster(
            EntityManager entityManager,
            int3 dimensions,
            float3 chunkSize,
            ClusterCreationSettings settings,
            bool anchorBottomLayer,
            float chunkMass,
            float strainThreshold,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            var dim = math.max(new int3(1), dimensions);
            int total;
            try
            {
                checked
                {
                    total = dim.x * dim.y * dim.z;
                    _ = total + 1;
                }
            }
            catch (OverflowException)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(dimensions),
                    dimensions,
                    "Grid cluster chunk count exceeds the representable allocation range."
                );
            }

            var size = math.max(new float3(DestructionConstants.MinColliderExtent * 2f), chunkSize);
            var halfExtents = size * 0.5f;
            var offset = new float3(dim.x - 1, dim.y - 1, dim.z - 1) * size * 0.5f;

            var inputs = default(NativeArray<ChunkBuildInput>);
            BlobAssetReference<Collider> sharedBoxCollider = default;
            var sharedColliderTransferred = false;

            try
            {
                inputs = new NativeArray<ChunkBuildInput>(total, Allocator.Temp);
                var idx = 0;
                for (var y = 0; y < dim.y; y++)
                {
                    for (var z = 0; z < dim.z; z++)
                    {
                        for (var x = 0; x < dim.x; x++)
                        {
                            inputs[idx++] = new ChunkBuildInput
                            {
                                LocalPosition = new float3(x * size.x, y * size.y, z * size.z) - offset,
                                LocalRotation = quaternion.identity,
                                HalfExtents = halfExtents,
                                Mass = chunkMass,
                                StrainThreshold = strainThreshold,
                                IsAnchor = anchorBottomLayer && y == 0,
                            };
                        }
                    }
                }

                sharedBoxCollider = DestructibleGraphBuilder.CreateChunkBoxCollider(
                    DestructibleGraphBuilder.ComputeInsetHalfExtents(halfExtents),
                    CollisionFilter.Default,
                    DestructibleGraphBuilder.CreateCollisionEventMaterial()
                );

                sharedColliderTransferred = true;
                return CreateClusterInternal(
                    entityManager,
                    inputs,
                    settings,
                    sharedBoxCollider,
                    ownsSharedCollider: true,
                    faultInjector: faultInjector
                );
            }
            catch
            {
                if (!sharedColliderTransferred && sharedBoxCollider.IsCreated)
                {
                    sharedBoxCollider.Dispose();
                }

                throw;
            }
            finally
            {
                if (inputs.IsCreated)
                {
                    inputs.Dispose();
                }
            }
        }

        private static RuntimeClusterHandle CreateClusterInternal(
            EntityManager entityManager,
            NativeArray<ChunkBuildInput> chunks,
            ClusterCreationSettings settings,
            BlobAssetReference<Collider> sharedChunkCollider,
            bool ownsSharedCollider,
            Action<ClusterCreationFaultPoint> faultInjector
        )
        {
            var count = chunks.Length;
            if (count == 0)
            {
                if (ownsSharedCollider && sharedChunkCollider.IsCreated)
                {
                    sharedChunkCollider.Dispose();
                }

                throw new ArgumentException("At least one chunk is required.", nameof(chunks));
            }

            int trackedEntityCapacity;
            try
            {
                trackedEntityCapacity = checked(count + 1);
            }
            catch (OverflowException)
            {
                if (ownsSharedCollider && sharedChunkCollider.IsCreated)
                {
                    sharedChunkCollider.Dispose();
                }

                throw new ArgumentOutOfRangeException(
                    nameof(chunks),
                    count,
                    "Chunk count exceeds the representable entity tracking capacity."
                );
            }

            Entity[] createdEntities = null;
            var createdEntityCount = 0;
            List<BlobAssetReference<Collider>> ownedColliders = null;
            var sharedColliderTracked = false;
            BlobAssetReference<DestructibleGraphBlob> graphBlob = default;
            var compoundChildren = default(NativeArray<CompoundCollider.ColliderBlobInstance>);
            var chunkElements = default(NativeArray<ClusterChunkElement>);
            var ownershipTransferred = false;

            try
            {
                createdEntities = new Entity[trackedEntityCapacity];
                ownedColliders = new List<BlobAssetReference<Collider>>(ownsSharedCollider ? 2 : trackedEntityCapacity);
                if (ownsSharedCollider && sharedChunkCollider.IsCreated)
                {
                    ownedColliders.Add(sharedChunkCollider);
                    sharedColliderTracked = true;
                }

                compoundChildren = new NativeArray<CompoundCollider.ColliderBlobInstance>(count, Allocator.Temp);

                graphBlob = DestructibleGraphBuilder.Build(
                    chunks,
                    settings.ProximityTolerance,
                    settings.DefaultConnectionStrength,
                    Allocator.Persistent
                );

                var filter = CollisionFilter.Default;
                var material = DestructibleGraphBuilder.CreateCollisionEventMaterial();
                var clusterEntity = entityManager.CreateEntity();
                createdEntities[createdEntityCount++] = clusterEntity;

                var worldRot = math.normalizesafe(settings.WorldRotation);
                var clusterTransform = LocalTransform.FromPositionRotation(settings.WorldPosition, worldRot);
                var clusterLtw = new LocalToWorld { Value = float4x4.TRS(settings.WorldPosition, worldRot, 1f) };

                entityManager.AddComponentData(clusterEntity, clusterTransform);
                entityManager.AddComponentData(clusterEntity, clusterLtw);

                chunkElements = new NativeArray<ClusterChunkElement>(count, Allocator.Temp);
                var totalMass = 0f;

                for (var i = 0; i < count; i++)
                {
                    ref var node = ref graphBlob.Value.Nodes[i];
                    totalMass += node.Mass;

                    var chunkEntity = entityManager.CreateEntity();
                    createdEntities[createdEntityCount++] = chunkEntity;

                    var chunkWorldPos = settings.WorldPosition + math.rotate(worldRot, node.LocalPosition);
                    var chunkWorldRot = math.mul(worldRot, node.LocalRotation);

                    entityManager.AddComponentData(
                        chunkEntity,
                        LocalTransform.FromPositionRotation(node.LocalPosition, node.LocalRotation)
                    );
                    entityManager.AddComponentData(
                        chunkEntity,
                        new LocalToWorld { Value = float4x4.TRS(chunkWorldPos, chunkWorldRot, 1f) }
                    );
                    entityManager.AddComponentData(chunkEntity, new Parent { Value = clusterEntity });
                    entityManager.AddComponentData(
                        chunkEntity,
                        new ChunkTag { ClusterEntity = clusterEntity, ChunkIndex = i }
                    );

                    BlobAssetReference<Collider> chunkCollider;
                    if (chunks[i].CustomCollider.IsCreated)
                    {
                        chunkCollider = chunks[i].CustomCollider;
                    }
                    else if (sharedChunkCollider.IsCreated)
                    {
                        chunkCollider = sharedChunkCollider;
                    }
                    else
                    {
                        chunkCollider = DestructibleGraphBuilder.CreateChunkBoxCollider(
                            DestructibleGraphBuilder.ComputeInsetHalfExtents(node.HalfExtents),
                            filter,
                            material
                        );
                        ownedColliders.Add(chunkCollider);
                    }

                    compoundChildren[i] = new CompoundCollider.ColliderBlobInstance
                    {
                        Collider = chunkCollider,
                        CompoundFromChild = new RigidTransform(node.LocalRotation, node.LocalPosition),
                        Entity = chunkEntity,
                    };

                    chunkElements[i] = new ClusterChunkElement
                    {
                        ChunkEntity = chunkEntity,
                        ChunkCollider = chunkCollider,
                        AccumulatedStrain = 0f,
                        AccumulatedLinearImpulse = float3.zero,
                        AccumulatedAngularImpulse = float3.zero,
                        State = ChunkState.Attached,
                        DetachmentGroupId = DestructionConstants.UnassignedDetachmentGroupId,
                    };

                    if (faultInjector != null)
                    {
                        faultInjector(ClusterCreationFaultPoint.AfterChunkEntityCreated);
                    }
                }

                var chunkBuffer = entityManager.AddBuffer<ClusterChunkElement>(clusterEntity);
                chunkBuffer.CopyFrom(chunkElements);
                chunkElements.Dispose();
                chunkElements = default;

                var edgeCount = graphBlob.Value.Edges.Length;
                var edgeBuffer = entityManager.AddBuffer<ActiveEdgeElement>(clusterEntity);
                edgeBuffer.ResizeUninitialized(edgeCount);
                for (var i = 0; i < edgeCount; i++)
                {
                    edgeBuffer[i] = new ActiveEdgeElement { IsActive = 1 };
                }

                var compoundCollider = CompoundCollider.Create(compoundChildren);
                ownedColliders.Add(compoundCollider);

                if (faultInjector != null)
                {
                    faultInjector(ClusterCreationFaultPoint.AfterCompoundColliderCreated);
                }

                entityManager.AddComponentData(
                    clusterEntity,
                    new DestructibleCluster
                    {
                        Graph = graphBlob,
                        InitialTotalMass = totalMass,
                        RemainingMass = totalMass,
                        CollisionDamageScale = math.max(0f, settings.CollisionDamageScale),
                        MinimumCollisionImpulse = math.max(0f, settings.MinimumCollisionImpulse),
                        DebrisMaxLifetime = math.max(0f, settings.DebrisMaxLifetime),
                        DebrisSleepSpeedThreshold = math.max(0f, settings.DebrisSleepSpeedThreshold),
                        DebrisSleepAngularSpeedThreshold = math.max(0f, settings.DebrisSleepAngularSpeedThreshold),
                        DebrisSleepDuration = math.max(0f, settings.DebrisSleepDuration),
                        DebrisRestBehavior = settings.DebrisRestBehavior,
                        IsDirty = 0,
                        IsStaticCluster = settings.IsStaticCluster ? (byte)1 : (byte)0,
                        IgnoreAnchors = 0,
                    }
                );

                entityManager.AddComponentData(clusterEntity, new PhysicsCollider { Value = compoundCollider });

                if (faultInjector != null)
                {
                    faultInjector(ClusterCreationFaultPoint.AfterPhysicsColliderAdded);
                }

                entityManager.AddSharedComponent(clusterEntity, new PhysicsWorldIndex());

                if (!settings.IsStaticCluster)
                {
                    unsafe
                    {
                        entityManager.AddComponentData(
                            clusterEntity,
                            PhysicsMass.CreateDynamic(compoundCollider.Value.MassProperties, totalMass)
                        );
                    }

                    entityManager.AddComponentData(clusterEntity, new PhysicsVelocity());
                }

                var record = new ClusterBlobOwnershipRecord(
                    entityManager.World,
                    createdEntities,
                    graphBlob,
                    ownedColliders
                );
                var handle = new RuntimeClusterHandle(clusterEntity, record);
                ownershipTransferred = true;
                return handle;
            }
            catch (Exception originalException)
            {
                if (!ownershipTransferred)
                {
                    RollbackCreatedCluster(
                        entityManager,
                        createdEntities,
                        createdEntityCount,
                        graphBlob,
                        ownedColliders,
                        sharedChunkCollider,
                        ownsSharedCollider && !sharedColliderTracked,
                        originalException
                    );
                }

                throw;
            }
            finally
            {
                if (chunkElements.IsCreated)
                {
                    chunkElements.Dispose();
                }

                if (compoundChildren.IsCreated)
                {
                    compoundChildren.Dispose();
                }
            }
        }

        private static void RollbackCreatedCluster(
            EntityManager entityManager,
            Entity[] createdEntities,
            int createdEntityCount,
            BlobAssetReference<DestructibleGraphBlob> graphBlob,
            List<BlobAssetReference<Collider>> ownedColliders,
            BlobAssetReference<Collider> untrackedSharedCollider,
            bool ownsUntrackedSharedCollider,
            Exception originalException
        )
        {
            var trackedEntities = SliceTrackedEntities(createdEntities, createdEntityCount);
            var combinedColliders = CollectOwnedColliders(
                ownedColliders,
                untrackedSharedCollider,
                ownsUntrackedSharedCollider
            );
            var record = new ClusterBlobOwnershipRecord(
                entityManager.World,
                trackedEntities,
                graphBlob,
                combinedColliders
            );

            if (trackedEntities.Length > 0)
            {
                try
                {
                    entityManager.CompleteAllTrackedJobs();

                    for (var i = trackedEntities.Length - 1; i >= 0; i--)
                    {
                        ClusterBlobOwnershipRecord.DestroyEntityComponentsAndEntity(entityManager, trackedEntities[i]);
                    }

                    for (var i = 0; i < trackedEntities.Length; i++)
                    {
                        var entity = trackedEntities[i];
                        if (entity != Entity.Null && entityManager.Exists(entity))
                        {
                            throw new InvalidOperationException(
                                "Rollback failed to destroy one or more created entities."
                            );
                        }
                    }
                }
                catch (Exception rollbackException)
                {
                    if (!record.IsReleased)
                    {
                        ClusterOwnershipRegistry.RegisterPending(record);
                    }

                    throw new AggregateException(
                        "Cluster creation failed and entity rollback did not complete; owned blobs were retained for deferred reclamation.",
                        originalException,
                        rollbackException
                    );
                }
            }

            record.ClearTrackedEntities();

            record.TryDisposeIfSafe(out var disposeErrors);
            if (disposeErrors != null && disposeErrors.Count > 0)
            {
                if (!record.IsReleased)
                {
                    ClusterOwnershipRegistry.RegisterPending(record);
                }

                var allExceptions = new List<Exception>(disposeErrors.Count + 1) { originalException };
                allExceptions.AddRange(disposeErrors);
                throw new AggregateException(
                    "Cluster creation failed and owned blob disposal threw an exception during rollback.",
                    allExceptions
                );
            }

            if (!record.IsReleased)
            {
                ClusterOwnershipRegistry.RegisterPending(record);
            }
        }

        private static Entity[] SliceTrackedEntities(Entity[] createdEntities, int createdEntityCount)
        {
            if (createdEntities == null || createdEntityCount <= 0)
            {
                return Array.Empty<Entity>();
            }

            if (createdEntityCount == createdEntities.Length)
            {
                return createdEntities;
            }

            var sliced = new Entity[createdEntityCount];
            Array.Copy(createdEntities, sliced, createdEntityCount);
            return sliced;
        }

        private static List<BlobAssetReference<Collider>> CollectOwnedColliders(
            List<BlobAssetReference<Collider>> ownedColliders,
            BlobAssetReference<Collider> untrackedSharedCollider,
            bool ownsUntrackedSharedCollider
        )
        {
            var result = new List<BlobAssetReference<Collider>>(
                (ownedColliders != null ? ownedColliders.Count : 0) + (ownsUntrackedSharedCollider ? 1 : 0)
            );

            if (ownedColliders != null)
            {
                for (var i = 0; i < ownedColliders.Count; i++)
                {
                    if (ownedColliders[i].IsCreated)
                    {
                        result.Add(ownedColliders[i]);
                    }
                }
            }

            if (ownsUntrackedSharedCollider && untrackedSharedCollider.IsCreated)
            {
                result.Add(untrackedSharedCollider);
            }

            return result;
        }
    }
}
