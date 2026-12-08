using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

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
        private static void ResetOnSubsystemRegistration()
        {
            Clear();
            if (!s_QuittingHookRegistered)
            {
                s_QuittingHookRegistered = true;
                UnityEngine.Application.quitting += Clear;
            }
        }

        [UnityEngine.OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            Clear();
        }

        [Unity.Scripting.LifecycleManagement.OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            Clear();
            if (s_QuittingHookRegistered)
            {
                UnityEngine.Application.quitting -= Clear;
                s_QuittingHookRegistered = false;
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
            var dims = type switch
            {
                MotorShapeType.Capsule => new float3(radius, height, 0f),
                MotorShapeType.Sphere => new float3(radius, 0f, 0f),
                MotorShapeType.Box => halfExtents * 2f,
                _ => new float3(radius, height, 0f),
            };

            var key = new CacheKey(type, dims, bevelRadius, filter);
            lock (s_Lock)
            {
                if (s_Cache.TryGetValue(key, out var existing) && existing.IsCreated)
                {
                    return existing;
                }

                var created = CreateColliderBlob(type, halfExtents, radius, height, bevelRadius, filter);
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

        private static BlobAssetReference<Collider> CreateColliderBlob(
            MotorShapeType type,
            float3 halfExtents,
            float radius,
            float height,
            float bevelRadius,
            CollisionFilter filter
        )
        {
            var material = Material.Default;
            switch (type)
            {
                case MotorShapeType.Capsule:
                {
                    var r = math.max(0.01f, radius);
                    var h = math.max(r * 2f, height);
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
                    var r = math.max(0.01f, radius);
                    return SphereCollider.Create(
                        new SphereGeometry { Center = float3.zero, Radius = r },
                        filter,
                        material
                    );
                }
                case MotorShapeType.Box:
                {
                    var size = math.max(new float3(0.02f), halfExtents * 2f);
                    var maxBevel = math.min(math.min(size.x, size.y), size.z) * 0.25f;
                    var bevel = math.clamp(bevelRadius, 0f, maxBevel);
                    return BoxCollider.Create(
                        new BoxGeometry
                        {
                            Center = float3.zero,
                            Orientation = quaternion.identity,
                            Size = size,
                            BevelRadius = bevel,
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
