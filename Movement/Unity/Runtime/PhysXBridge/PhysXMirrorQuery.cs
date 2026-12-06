using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using UnityKits.Movement.Core;
using DotsCollider = Unity.Physics.Collider;
using DotsRaycastHit = Unity.Physics.RaycastHit;

namespace UnityKits.Movement.PhysXBridge
{
    internal readonly struct MirroredHit
    {
        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly float Distance;
        public readonly UnityEngine.Collider Collider;

        public MirroredHit(Vector3 point, Vector3 normal, float distance, UnityEngine.Collider collider)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Collider = collider;
        }
    }

    internal static unsafe class PhysXMirrorQuery
    {
        private static CollisionFilter CreateFilter(int layerMask)
        {
            return new CollisionFilter
            {
                BelongsTo = ~0u,
                CollidesWith = unchecked((uint)layerMask),
                GroupIndex = 0,
            };
        }

        public static int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, int layerMask, Span<MirroredHit> results)
        {
            if (distance <= 0f || results.Length == 0)
            {
                return 0;
            }

            var center = (top + bottom) * 0.5f;
            var height = Vector3.Distance(top, bottom) + radius * 2f;
            var colFilter = CreateFilter(layerMask);
            var blob = MotorColliderCache.GetOrCreateCollider(MotorShapeType.Capsule, new float3(radius, height * 0.5f, radius), radius, height, 0f, colFilter);
            var service = PhysXWorldMirrorService.Instance;
            var collisionWorld = service.GetCollisionWorld(UnityEngine.Time.fixedDeltaTime);

            var start = (float3)center;
            var input = new ColliderCastInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Orientation = quaternion.identity,
                Start = start,
                End = start + (float3)direction * distance,
            };

            var collector = new FixedCastCollector(1f);
            collisionWorld.CastCollider(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < results.Length; i++)
            {
                var raw = collector.Hits[i];
                if (!service.TryGetCollider(raw.Entity, out var col))
                {
                    continue;
                }

                results[written++] = new MirroredHit(raw.Position, raw.SurfaceNormal, raw.Fraction * distance, col);
            }

            return written;
        }

        public static int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, int layerMask, Span<MirroredHit> results)
        {
            if (distance <= 0f || results.Length == 0)
            {
                return 0;
            }

            var colFilter = CreateFilter(layerMask);
            var blob = MotorColliderCache.GetOrCreateCollider(MotorShapeType.Sphere, new float3(radius), radius, radius * 2f, 0f, colFilter);
            var service = PhysXWorldMirrorService.Instance;
            var collisionWorld = service.GetCollisionWorld(UnityEngine.Time.fixedDeltaTime);

            var start = (float3)center;
            var input = new ColliderCastInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Orientation = quaternion.identity,
                Start = start,
                End = start + (float3)direction * distance,
            };

            var collector = new FixedCastCollector(1f);
            collisionWorld.CastCollider(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < results.Length; i++)
            {
                var raw = collector.Hits[i];
                if (!service.TryGetCollider(raw.Entity, out var col))
                {
                    continue;
                }

                results[written++] = new MirroredHit(raw.Position, raw.SurfaceNormal, raw.Fraction * distance, col);
            }

            return written;
        }

        public static int CastRay(Vector3 origin, Vector3 direction, float distance, int layerMask, Span<MirroredHit> results)
        {
            if (distance <= 0f || results.Length == 0)
            {
                return 0;
            }

            var start = (float3)origin;
            var input = new RaycastInput
            {
                Start = start,
                End = start + (float3)direction * distance,
                Filter = CreateFilter(layerMask),
            };

            var service = PhysXWorldMirrorService.Instance;
            var collisionWorld = service.GetCollisionWorld(UnityEngine.Time.fixedDeltaTime);
            var collector = new FixedRayCollector(1f);
            collisionWorld.CastRay(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < results.Length; i++)
            {
                var raw = collector.Hits[i];
                if (!service.TryGetCollider(raw.Entity, out var col))
                {
                    continue;
                }

                results[written++] = new MirroredHit(raw.Position, raw.SurfaceNormal, raw.Fraction * distance, col);
            }

            return written;
        }

        public static int OverlapCapsuleDistance(Vector3 center, float radius, float height, int layerMask, Span<MirroredHit> results)
        {
            if (results.Length == 0)
            {
                return 0;
            }

            var colFilter = CreateFilter(layerMask);
            var blob = MotorColliderCache.GetOrCreateCollider(MotorShapeType.Capsule, new float3(radius, height * 0.5f, radius), radius, height, 0f, colFilter);
            var service = PhysXWorldMirrorService.Instance;
            var collisionWorld = service.GetCollisionWorld(UnityEngine.Time.fixedDeltaTime);

            var input = new ColliderDistanceInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Transform = new RigidTransform(quaternion.identity, (float3)center),
                MaxDistance = 0f,
            };

            var collector = new FixedDistanceCollector(0f);
            collisionWorld.CalculateDistance(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < results.Length; i++)
            {
                var raw = collector.Hits[i];
                if (raw.Distance >= 0f || !service.TryGetCollider(raw.Entity, out var col))
                {
                    continue;
                }

                results[written++] = new MirroredHit(raw.Position, raw.SurfaceNormal, -raw.Distance, col);
            }

            return written;
        }

        private struct FixedCastCollector : ICollector<ColliderCastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<ColliderCastHit> Hits;

            public FixedCastCollector(float maxFraction)
            {
                MaxFraction = maxFraction;
                Hits = default;
            }

            public bool AddHit(ColliderCastHit hit)
            {
                if (Hits.Length >= 16)
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }

        private struct FixedRayCollector : ICollector<DotsRaycastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<DotsRaycastHit> Hits;

            public FixedRayCollector(float maxFraction)
            {
                MaxFraction = maxFraction;
                Hits = default;
            }

            public bool AddHit(DotsRaycastHit hit)
            {
                if (Hits.Length >= 16)
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }

        private struct FixedDistanceCollector : ICollector<DistanceHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<DistanceHit> Hits;

            public FixedDistanceCollector(float maxDistance)
            {
                MaxFraction = maxDistance;
                Hits = default;
            }

            public bool AddHit(DistanceHit hit)
            {
                if (Hits.Length >= 16)
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }
    }
}
