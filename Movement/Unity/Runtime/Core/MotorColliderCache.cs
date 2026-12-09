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

        private static readonly Dictionary<CacheKey, BlobAssetReference<Collider>> s_Cache =
            new Dictionary<CacheKey, BlobAssetReference<Collider>>();
        private static readonly object s_Lock = new object();
        private static bool s_QuittingHookRegistered;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitializeOnSubsystemRegistration()
        {
            Clear();
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnEnteringPlayMode]
        private static void ResetOnEnteringPlayMode()
        {
            Clear();
            EnsureQuittingHookRegistered();
        }

        [UnityEngine.OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            Clear();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            Clear();
            lock (s_Lock)
            {
                if (s_QuittingHookRegistered)
                {
                    UnityEngine.Application.quitting -= Clear;
                    s_QuittingHookRegistered = false;
                }
            }
        }

        private static void EnsureQuittingHookRegistered()
        {
            lock (s_Lock)
            {
                if (!s_QuittingHookRegistered)
                {
                    s_QuittingHookRegistered = true;
                    UnityEngine.Application.quitting += Clear;
                }
            }
        }

        public static int CachedCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Cache.Count;
                }
            }
        }

        public static MotorColliderSet GetOrCreateSet(in MotorShapeMeta shape, CollisionFilter filter)
        {
            var standing = GetOrCreateCollider(
                shape.Type,
                shape.HalfExtents,
                shape.Radius,
                shape.StandingHeight,
                shape.BevelRadius,
                filter
            );
            var crouching = shape.CanCrouch
                ? GetOrCreateCollider(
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

            var key = new CacheKey(type, clampedDims, clampedBevel, filter);
            lock (s_Lock)
            {
                if (!s_QuittingHookRegistered)
                {
                    s_QuittingHookRegistered = true;
                    UnityEngine.Application.quitting += Clear;
                }

                if (s_Cache.TryGetValue(key, out var existing) && existing.IsCreated)
                {
                    return existing;
                }

                var created = CreateColliderBlobFromNormalized(type, clampedDims, clampedBevel, filter);
                s_Cache[key] = created;
                return created;
            }
        }

        public static void Clear()
        {
            lock (s_Lock)
            {
                foreach (var kv in s_Cache)
                {
                    if (kv.Value.IsCreated)
                    {
                        kv.Value.Dispose();
                    }
                }

                s_Cache.Clear();
            }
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
