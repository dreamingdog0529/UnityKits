using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scripting.LifecycleManagement;

namespace UnityKits.Movement
{
    public static partial class MotorColliderCache
    {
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
            public readonly List<World> Borrowers = new List<World>(2);

            public void AddBorrower(World world)
            {
                for (var i = 0; i < Borrowers.Count; i++)
                {
                    if (ReferenceEquals(Borrowers[i], world))
                    {
                        return;
                    }
                }

                Borrowers.Add(world);
            }

            public void PruneDisposedBorrowers()
            {
                for (var i = Borrowers.Count - 1; i >= 0; i--)
                {
                    var borrower = Borrowers[i];
                    if (borrower == null || !borrower.IsCreated)
                    {
                        Borrowers.RemoveAt(i);
                    }
                }
            }

            public bool HasLiveBorrower()
            {
                for (var i = 0; i < Borrowers.Count; i++)
                {
                    var borrower = Borrowers[i];
                    if (borrower != null && borrower.IsCreated)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private static readonly Dictionary<CacheKey, CacheEntry> _cache = new Dictionary<CacheKey, CacheEntry>();
        private static readonly List<CacheKey> _reclaimKeys = new List<CacheKey>();
        private static readonly object _lock = new object();
        private static bool _quittingHookRegistered;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitializeOnSubsystemRegistration()
        {
            ReclaimUnused();
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnEnteringPlayMode]
        private static void ResetOnEnteringPlayMode()
        {
            ReclaimUnused();
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            ReclaimUnused();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            ReclaimUnused();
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
            ReclaimUnused();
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
                    foreach (var kv in _cache)
                    {
                        var borrowers = kv.Value.Borrowers;
                        for (var i = 0; i < borrowers.Count; i++)
                        {
                            var borrower = borrowers[i];
                            if (borrower != null && borrower.IsCreated)
                            {
                                count++;
                            }
                        }
                    }

                    return count;
                }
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
            lock (_lock)
            {
                EnsureQuittingHookRegisteredLocked();
                ReclaimDisposedEntriesLocked();

                if (_cache.TryGetValue(key, out var existing) && existing.Blob.IsCreated)
                {
                    existing.AddBorrower(world);
                    return existing.Blob;
                }

                var created = CreateColliderBlobFromNormalized(type, clampedDims, clampedBevel, filter);
                var entry = new CacheEntry { Blob = created };
                entry.AddBorrower(world);
                _cache[key] = entry;
                return created;
            }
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
            }
        }

        internal static int ReclaimUnused()
        {
            lock (_lock)
            {
                return ReclaimDisposedEntriesLocked();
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

        private static bool HasAnyLiveBorrowerLocked()
        {
            foreach (var kv in _cache)
            {
                if (kv.Value.HasLiveBorrower())
                {
                    return true;
                }
            }

            return false;
        }

        private static int ReclaimDisposedEntriesLocked()
        {
            _reclaimKeys.Clear();
            foreach (var kv in _cache)
            {
                var entry = kv.Value;
                entry.PruneDisposedBorrowers();
                if (entry.Borrowers.Count == 0)
                {
                    _reclaimKeys.Add(kv.Key);
                }
            }

            var reclaimed = _reclaimKeys.Count;
            for (var i = 0; i < reclaimed; i++)
            {
                var key = _reclaimKeys[i];
                if (_cache.TryGetValue(key, out var entry))
                {
                    if (entry.Blob.IsCreated)
                    {
                        entry.Blob.Dispose();
                    }

                    _cache.Remove(key);
                }
            }

            _reclaimKeys.Clear();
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
