using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scripting.LifecycleManagement;

namespace UnityKits.Movement
{
    [DisableAutoCreation]
    internal sealed partial class MotorColliderCacheWorldShutdownSystem : SystemBase
    {
        protected override void OnCreate()
        {
            Enabled = false;
        }

        protected override void OnUpdate() { }

        protected override void OnDestroy()
        {
            MotorColliderCache.NotifyWorldShuttingDown(World);
        }
    }

    public static partial class MotorColliderCache
    {
        private enum CacheLifecycleState
        {
            Accepting,
            ExitingPlayMode,
            ApplicationQuitting,
            CodeUnloading,
        }

        private sealed class ReferenceWorldComparer : IEqualityComparer<World>
        {
            public static readonly ReferenceWorldComparer Instance = new ReferenceWorldComparer();

            public bool Equals(World x, World y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(World obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly MotorShapeType Type;
            public readonly int DimX;
            public readonly int DimY;
            public readonly int DimZ;
            public readonly int Bevel;
            public readonly uint BelongsTo;
            public readonly uint CollidesWith;
            public readonly int GroupIndex;

            public CacheKey(MotorShapeType type, float3 dims, float bevel, CollisionFilter filter)
            {
                Type = type;
                DimX = (int)math.round(dims.x * 1000f);
                DimY = (int)math.round(dims.y * 1000f);
                DimZ = (int)math.round(dims.z * 1000f);
                Bevel = (int)math.round(bevel * 10000f);
                BelongsTo = filter.BelongsTo;
                CollidesWith = filter.CollidesWith;
                GroupIndex = filter.GroupIndex;
            }

            public bool Equals(CacheKey other)
            {
                return Type == other.Type
                    && DimX == other.DimX
                    && DimY == other.DimY
                    && DimZ == other.DimZ
                    && Bevel == other.Bevel
                    && BelongsTo == other.BelongsTo
                    && CollidesWith == other.CollidesWith
                    && GroupIndex == other.GroupIndex;
            }

            public override bool Equals(object obj)
            {
                return obj is CacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = (int)Type;
                    hash = (hash * 397) ^ DimX;
                    hash = (hash * 397) ^ DimY;
                    hash = (hash * 397) ^ DimZ;
                    hash = (hash * 397) ^ Bevel;
                    hash = (hash * 397) ^ (int)BelongsTo;
                    hash = (hash * 397) ^ (int)CollidesWith;
                    hash = (hash * 397) ^ GroupIndex;
                    return hash;
                }
            }
        }

        private sealed class CacheEntry
        {
            public BlobAssetReference<Collider> Blob;
            public readonly HashSet<World> Borrowers = new HashSet<World>(ReferenceWorldComparer.Instance);
        }

        private sealed class WorldLeaseState
        {
            public readonly HashSet<CacheKey> Keys = new HashSet<CacheKey>();
            public bool IsShuttingDown;
            public bool ShutdownMonitorRequested;
        }

        private static readonly Dictionary<CacheKey, CacheEntry> _cache = new Dictionary<CacheKey, CacheEntry>();
        private static readonly Dictionary<World, WorldLeaseState> _worlds = new Dictionary<World, WorldLeaseState>(
            ReferenceWorldComparer.Instance
        );
        private static readonly List<World> _reclaimWorlds = new List<World>();
        private static readonly object _lock = new object();
        private static CacheLifecycleState _lifecycleState = CacheLifecycleState.Accepting;
        private static bool _quittingHookRegistered;
        private static bool _hasPendingReclaim;
#if UNITY_EDITOR
        private static bool _editorPlayModeHookRegistered;
        private static bool _editorDeferredReclaimRegistered;
#endif

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitializeOnSubsystemRegistration()
        {
            ResumeAcceptingAndReclaim();
        }

        [UnityEngine.OnEnteringPlayMode]
        private static void ResetOnEnteringPlayMode()
        {
            ResumeAcceptingAndReclaim();
        }

        [UnityEngine.OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            BeginExitingPlayMode();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            int remainingEntries;
            var remainingLiveWorlds = 0;

            lock (_lock)
            {
                _lifecycleState = CacheLifecycleState.CodeUnloading;
                ReclaimDisposedWorldsLocked();
                UnregisterLifecycleHooksLocked();

                remainingEntries = _cache.Count;
                foreach (var kv in _worlds)
                {
                    if (kv.Key != null && kv.Key.IsCreated)
                    {
                        remainingLiveWorlds++;
                    }
                }
            }

            // Do not force-dispose blobs borrowed by live Worlds during unload to avoid use-after-free.
            if (remainingEntries > 0)
            {
                UnityEngine.Debug.LogWarning(
                    $"MotorColliderCache: {remainingEntries} cached collider blob(s) remain borrowed by {remainingLiveWorlds} live World(s) during code unloading. "
                        + "Blobs are not force-disposed to avoid use-after-free; dispose borrowing Worlds before unloading to reclaim them."
                );
            }
        }

        private static void HandleApplicationQuitting()
        {
            lock (_lock)
            {
                if (_lifecycleState != CacheLifecycleState.CodeUnloading)
                {
                    _lifecycleState = CacheLifecycleState.ApplicationQuitting;
                }

                ReclaimDisposedWorldsLocked();
            }
        }

        private static void ResumeAcceptingAndReclaim()
        {
            lock (_lock)
            {
                _lifecycleState = CacheLifecycleState.Accepting;
                ReclaimDisposedWorldsLocked();
                EnsureLifecycleHooksRegisteredLocked();
            }
        }

        private static void BeginExitingPlayMode()
        {
            lock (_lock)
            {
                if (_lifecycleState != CacheLifecycleState.CodeUnloading)
                {
                    _lifecycleState = CacheLifecycleState.ExitingPlayMode;
                }

                ReclaimDisposedWorldsLocked();
#if UNITY_EDITOR
                if (_cache.Count > 0 || _hasPendingReclaim)
                {
                    ScheduleEditorDeferredReclaimLocked();
                }
#endif
            }
        }

        private static void EnsureLifecycleHooksRegisteredLocked()
        {
            if (_lifecycleState == CacheLifecycleState.CodeUnloading)
            {
                return;
            }

            if (!_quittingHookRegistered)
            {
                _quittingHookRegistered = true;
                UnityEngine.Application.quitting += HandleApplicationQuitting;
            }

#if UNITY_EDITOR
            if (!_editorPlayModeHookRegistered)
            {
                _editorPlayModeHookRegistered = true;
                UnityEditor.EditorApplication.playModeStateChanged += HandleEditorPlayModeStateChanged;
            }
#endif
        }

        private static void UnregisterLifecycleHooksLocked()
        {
            if (_quittingHookRegistered)
            {
                UnityEngine.Application.quitting -= HandleApplicationQuitting;
                _quittingHookRegistered = false;
            }

#if UNITY_EDITOR
            if (_editorPlayModeHookRegistered)
            {
                UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeStateChanged;
                _editorPlayModeHookRegistered = false;
            }

            if (_editorDeferredReclaimRegistered)
            {
                UnityEditor.EditorApplication.update -= HandleEditorDeferredReclaim;
                _editorDeferredReclaimRegistered = false;
            }
#endif
        }

#if UNITY_EDITOR
        private static void HandleEditorPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                BeginExitingPlayMode();
                return;
            }

            if (state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                lock (_lock)
                {
                    ReclaimDisposedWorldsLocked();
                    if (_lifecycleState == CacheLifecycleState.ExitingPlayMode)
                    {
                        _lifecycleState = CacheLifecycleState.Accepting;
                    }

                    if (!_hasPendingReclaim && _editorDeferredReclaimRegistered)
                    {
                        UnityEditor.EditorApplication.update -= HandleEditorDeferredReclaim;
                        _editorDeferredReclaimRegistered = false;
                    }
                }
            }
        }

        private static void ScheduleEditorDeferredReclaimLocked()
        {
            if (_lifecycleState == CacheLifecycleState.CodeUnloading || _editorDeferredReclaimRegistered)
            {
                return;
            }

            _editorDeferredReclaimRegistered = true;
            UnityEditor.EditorApplication.update += HandleEditorDeferredReclaim;
        }

        private static void HandleEditorDeferredReclaim()
        {
            lock (_lock)
            {
                ReclaimDisposedWorldsLocked();
                if (!_hasPendingReclaim && _lifecycleState != CacheLifecycleState.ExitingPlayMode)
                {
                    if (_editorDeferredReclaimRegistered)
                    {
                        UnityEditor.EditorApplication.update -= HandleEditorDeferredReclaim;
                        _editorDeferredReclaimRegistered = false;
                    }
                }
            }
        }
#endif

        public static int CachedCount
        {
            get
            {
                lock (_lock)
                {
                    return _cache.Count;
                }
            }
        }

        internal static int ActiveLeaseCount
        {
            get
            {
                lock (_lock)
                {
                    var count = 0;
                    foreach (var kv in _worlds)
                    {
                        if (kv.Key != null && kv.Key.IsCreated)
                        {
                            count += kv.Value.Keys.Count;
                        }
                    }

                    return count;
                }
            }
        }

        internal static bool IsAcceptingLeases
        {
            get
            {
                lock (_lock)
                {
                    return _lifecycleState == CacheLifecycleState.Accepting;
                }
            }
        }

        internal static bool IsWorldShuttingDown(World world)
        {
            if (world == null)
            {
                return false;
            }

            lock (_lock)
            {
                return _worlds.TryGetValue(world, out var state) && state.IsShuttingDown;
            }
        }

        internal static void NotifyWorldShuttingDown(World world)
        {
            if (world == null)
            {
                return;
            }

            lock (_lock)
            {
                if (_worlds.TryGetValue(world, out var state))
                {
                    state.IsShuttingDown = true;
                    _hasPendingReclaim = true;
                }

                // Reclaim any already-disposed Worlds while keeping this still-created World's blobs intact.
                ReclaimDisposedWorldsLocked();
#if UNITY_EDITOR
                if (_hasPendingReclaim)
                {
                    ScheduleEditorDeferredReclaimLocked();
                }
#endif
            }
        }

        public static MotorColliderSet GetOrCreateSet(World world, in MotorShapeMeta shape, CollisionFilter filter)
        {
            ValidateWorld(world);

            var standing = GetOrCreateCollider(
                world,
                shape.Type,
                shape.HalfExtents,
                shape.Radius,
                shape.StandingHeight,
                shape.BevelRadius,
                filter
            );
            var crouching = shape.CanCrouch
                ? GetOrCreateCollider(
                    world,
                    shape.Type,
                    new float3(shape.HalfExtents.x, shape.CrouchHeight * 0.5f, shape.HalfExtents.z),
                    shape.Radius,
                    shape.CrouchHeight,
                    shape.BevelRadius,
                    filter
                )
                : standing;

            return new MotorColliderSet { StandingCollider = standing, CrouchingCollider = crouching };
        }

        public static BlobAssetReference<Collider> GetOrCreateCollider(
            World world,
            MotorShapeType type,
            float3 halfExtents,
            float radius,
            float height,
            float bevelRadius,
            CollisionFilter filter
        )
        {
            ValidateWorld(world);
            NormalizeDimensions(
                type,
                halfExtents,
                radius,
                height,
                bevelRadius,
                out var clampedDims,
                out var clampedBevel
            );

            var key = new CacheKey(type, clampedDims, clampedBevel, filter);
            BlobAssetReference<Collider> result;
            var needShutdownMonitor = false;

            lock (_lock)
            {
                EnsureAcceptingForWorldLocked(world, out var worldState);
                EnsureLifecycleHooksRegisteredLocked();

                if (_hasPendingReclaim)
                {
                    ReclaimDisposedWorldsLocked();
                    _worlds.TryGetValue(world, out worldState);
                }

                if (_cache.TryGetValue(key, out var existing) && existing.Blob.IsCreated)
                {
                    if (worldState != null && existing.Borrowers.Contains(world))
                    {
                        return existing.Blob;
                    }

                    AttachBorrowerLocked(world, key, existing, worldState, out needShutdownMonitor);
                    result = existing.Blob;
                }
                else
                {
                    var created = CreateColliderBlobFromNormalized(type, clampedDims, clampedBevel, filter);
                    var entry = existing ?? new CacheEntry();
                    entry.Blob = created;
                    AttachBorrowerLocked(world, key, entry, worldState, out needShutdownMonitor);
                    _cache[key] = entry;
                    result = created;
                }
            }

            // Attach outside _lock to avoid lock-ordering conflicts with World system creation.
            if (needShutdownMonitor)
            {
                AttachWorldShutdownMonitor(world);
            }

            return result;
        }

        public static void Clear()
        {
            lock (_lock)
            {
                if (HasAnyLiveBorrowerLocked())
                {
                    throw new InvalidOperationException(
                        "Cannot clear MotorColliderCache while active Worlds are still borrowing cached colliders."
                    );
                }

                foreach (var kv in _cache)
                {
                    if (kv.Value.Blob.IsCreated)
                    {
                        kv.Value.Blob.Dispose();
                    }
                }

                _cache.Clear();
                _worlds.Clear();
                _hasPendingReclaim = false;
#if UNITY_EDITOR
                if (_editorDeferredReclaimRegistered && _lifecycleState != CacheLifecycleState.ExitingPlayMode)
                {
                    UnityEditor.EditorApplication.update -= HandleEditorDeferredReclaim;
                    _editorDeferredReclaimRegistered = false;
                }
#endif
            }
        }

        internal static int ReclaimUnused()
        {
            lock (_lock)
            {
                return ReclaimDisposedWorldsLocked();
            }
        }

        private static void ValidateWorld(World world)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            if (!world.IsCreated)
            {
                throw new ObjectDisposedException(
                    nameof(World),
                    "Cannot borrow a cached collider for a disposed World."
                );
            }
        }

        private static void EnsureAcceptingForWorldLocked(World world, out WorldLeaseState worldState)
        {
            if (_lifecycleState != CacheLifecycleState.Accepting)
            {
                throw new InvalidOperationException(
                    $"Cannot borrow a cached collider while MotorColliderCache is in {_lifecycleState} state."
                );
            }

            if (_worlds.TryGetValue(world, out worldState) && worldState.IsShuttingDown)
            {
                throw new ObjectDisposedException(
                    nameof(World),
                    "Cannot borrow a cached collider for a World that is shutting down."
                );
            }
        }

        private static void AttachBorrowerLocked(
            World world,
            CacheKey key,
            CacheEntry entry,
            WorldLeaseState worldState,
            out bool needShutdownMonitor
        )
        {
            if (worldState == null)
            {
                worldState = new WorldLeaseState();
                _worlds[world] = worldState;
            }

            entry.Borrowers.Add(world);
            worldState.Keys.Add(key);

            if (!worldState.ShutdownMonitorRequested)
            {
                worldState.ShutdownMonitorRequested = true;
                needShutdownMonitor = true;
            }
            else
            {
                needShutdownMonitor = false;
            }
        }

        private static void AttachWorldShutdownMonitor(World world)
        {
            if (world == null || !world.IsCreated)
            {
                MarkPendingReclaim();
                return;
            }

            try
            {
                world.GetOrCreateSystemManaged<MotorColliderCacheWorldShutdownSystem>();
            }
            catch (ObjectDisposedException)
            {
                MarkPendingReclaim();
            }
        }

        private static void MarkPendingReclaim()
        {
            lock (_lock)
            {
                _hasPendingReclaim = true;
#if UNITY_EDITOR
                ScheduleEditorDeferredReclaimLocked();
#endif
            }
        }

        private static bool HasAnyLiveBorrowerLocked()
        {
            foreach (var kv in _worlds)
            {
                if (kv.Key != null && kv.Key.IsCreated)
                {
                    return true;
                }
            }

            return false;
        }

        private static int ReclaimDisposedWorldsLocked()
        {
            if (_worlds.Count == 0)
            {
                _hasPendingReclaim = false;
                return 0;
            }

            _reclaimWorlds.Clear();
            var hasShuttingDownLiveWorld = false;
            foreach (var kv in _worlds)
            {
                var world = kv.Key;
                if (world == null || !world.IsCreated)
                {
                    _reclaimWorlds.Add(world);
                }
                else if (kv.Value.IsShuttingDown)
                {
                    hasShuttingDownLiveWorld = true;
                }
            }

            var reclaimed = 0;
            for (var i = 0; i < _reclaimWorlds.Count; i++)
            {
                var disposedWorld = _reclaimWorlds[i];
                if (!_worlds.TryGetValue(disposedWorld, out var worldState))
                {
                    continue;
                }

                _worlds.Remove(disposedWorld);
                foreach (var key in worldState.Keys)
                {
                    if (!_cache.TryGetValue(key, out var entry))
                    {
                        continue;
                    }

                    entry.Borrowers.Remove(disposedWorld);
                    if (entry.Borrowers.Count == 0)
                    {
                        if (entry.Blob.IsCreated)
                        {
                            entry.Blob.Dispose();
                        }

                        _cache.Remove(key);
                        reclaimed++;
                    }
                }
            }

            _reclaimWorlds.Clear();
            _hasPendingReclaim = hasShuttingDownLiveWorld;
            return reclaimed;
        }

        internal static BlobAssetReference<Collider> CreateColliderBlob(
            MotorShapeType type,
            float3 halfExtents,
            float radius,
            float height,
            float bevelRadius,
            CollisionFilter filter
        )
        {
            NormalizeDimensions(
                type,
                halfExtents,
                radius,
                height,
                bevelRadius,
                out var clampedDims,
                out var clampedBevel
            );
            return CreateColliderBlobFromNormalized(type, clampedDims, clampedBevel, filter);
        }

        private static void NormalizeDimensions(
            MotorShapeType type,
            float3 halfExtents,
            float radius,
            float height,
            float bevelRadius,
            out float3 clampedDims,
            out float clampedBevel
        )
        {
            switch (type)
            {
                case MotorShapeType.Capsule:
                {
                    var r = math.isfinite(radius) ? math.max(0.01f, radius) : 0.01f;
                    var h = math.isfinite(height) ? math.max(r * 2f, height) : r * 2f;
                    clampedDims = new float3(r, h, 0f);
                    clampedBevel = 0f;
                    return;
                }
                case MotorShapeType.Sphere:
                {
                    var r = math.isfinite(radius) ? math.max(0.01f, radius) : 0.01f;
                    clampedDims = new float3(r, 0f, 0f);
                    clampedBevel = 0f;
                    return;
                }
                case MotorShapeType.Box:
                {
                    var rawSize = halfExtents * 2f;
                    var size = new float3(
                        math.isfinite(rawSize.x) ? math.max(0.02f, rawSize.x) : 0.02f,
                        math.isfinite(rawSize.y) ? math.max(0.02f, rawSize.y) : 0.02f,
                        math.isfinite(rawSize.z) ? math.max(0.02f, rawSize.z) : 0.02f
                    );
                    var maxBevel = math.min(math.min(size.x, size.y), size.z) * 0.25f;
                    clampedDims = size;
                    clampedBevel = math.isfinite(bevelRadius) ? math.clamp(bevelRadius, 0f, maxBevel) : 0f;
                    return;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported MotorShapeType.");
            }
        }

        private static BlobAssetReference<Collider> CreateColliderBlobFromNormalized(
            MotorShapeType type,
            float3 clampedDims,
            float clampedBevel,
            CollisionFilter filter
        )
        {
            var material = Material.Default;
            switch (type)
            {
                case MotorShapeType.Capsule:
                {
                    var r = clampedDims.x;
                    var h = clampedDims.y;
                    var halfSegment = math.max(0f, h * 0.5f - r);
                    return CapsuleCollider.Create(
                        new CapsuleGeometry
                        {
                            Vertex0 = new float3(0f, -halfSegment, 0f),
                            Vertex1 = new float3(0f, halfSegment, 0f),
                            Radius = r,
                        },
                        filter,
                        material
                    );
                }
                case MotorShapeType.Sphere:
                {
                    return SphereCollider.Create(
                        new SphereGeometry { Center = float3.zero, Radius = clampedDims.x },
                        filter,
                        material
                    );
                }
                case MotorShapeType.Box:
                {
                    return BoxCollider.Create(
                        new BoxGeometry
                        {
                            Center = float3.zero,
                            Orientation = quaternion.identity,
                            Size = clampedDims,
                            BevelRadius = clampedBevel,
                        },
                        filter,
                        material
                    );
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported MotorShapeType.");
            }
        }
    }
}
