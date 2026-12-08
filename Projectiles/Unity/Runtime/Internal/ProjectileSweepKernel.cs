using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Projectiles
{
    [BurstCompile]
    internal static unsafe class ProjectileSweepKernel
    {
        public const float RaycastRadiusThreshold = 1e-4f;
        public const float MinDirectionLengthSq = 1e-10f;
        public const float SkinOffset = 0.002f;
        public const int MaxSubstepsPerStep = 8;

        public struct SweepHitResult
        {
            public bool HasHit;
            public Entity Entity;
            public ColliderKey ColliderKey;
            public float3 Position;
            public float3 Normal;
            public float Fraction;
            public uint BelongsTo;
        }

        public static float3 IntegrateVelocity(float3 velocity, float3 gravity, float drag, float maxSpeed, float dt)
        {
            var next = velocity + gravity * dt;
            if (drag > 0f)
            {
                var damping = math.max(0f, 1f - drag * dt);
                next *= damping;
            }

            if (maxSpeed > 0f)
            {
                var speedSq = math.lengthsq(next);
                var maxSpeedSq = maxSpeed * maxSpeed;
                if (speedSq > maxSpeedSq)
                {
                    next *= maxSpeed * math.rsqrt(speedSq);
                }
            }

            return next;
        }

        public static ProjectileHitOutcome ResolveHitOutcome(
            uint hitBelongsTo,
            int remainingPierces,
            uint pierceLayerMask,
            int remainingBounces,
            uint bounceLayerMask
        )
        {
            if (remainingPierces > 0 && (hitBelongsTo & pierceLayerMask) != 0u)
            {
                return ProjectileHitOutcome.Pierced;
            }

            if (remainingBounces > 0 && (hitBelongsTo & bounceLayerMask) != 0u)
            {
                return ProjectileHitOutcome.Bounced;
            }

            return ProjectileHitOutcome.Impacted;
        }

        public static float3 ComputeBounceVelocity(
            float3 velocity,
            float3 normal,
            float restitution,
            float bounceDamping
        )
        {
            var n = math.normalizesafe(normal, math.up());
            var normalSpeed = math.dot(velocity, n);
            var normalComponent = normalSpeed * n;
            var tangentComponent = velocity - normalComponent;
            var tangentFactor = math.clamp(1f - bounceDamping, 0f, 1f);
            return tangentComponent * tangentFactor - normalComponent * restitution;
        }

        public static float3 RotateDirectionTowards(float3 currentDir, float3 targetDir, float maxRadians)
        {
            var cosAngle = math.clamp(math.dot(currentDir, targetDir), -1f, 1f);
            var angle = math.acos(cosAngle);
            if (angle <= 1e-5f || maxRadians >= angle)
            {
                return targetDir;
            }

            var axis = math.cross(currentDir, targetDir);
            var axisLenSq = math.lengthsq(axis);
            if (axisLenSq <= 1e-10f)
            {
                // ほぼ真逆の方向：直交ベクトルを軸にする
                var fallback = math.abs(currentDir.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                axis = math.normalize(math.cross(currentDir, fallback));
            }
            else
            {
                axis *= math.rsqrt(axisLenSq);
            }

            var rot = quaternion.AxisAngle(axis, maxRadians);
            return math.normalizesafe(math.mul(rot, currentDir), targetDir);
        }

        public static bool ShouldDetonate(DetonationTrigger trigger, ProjectileExpireReason reason)
        {
            return trigger switch
            {
                DetonationTrigger.OnImpact => reason == ProjectileExpireReason.Impacted,
                DetonationTrigger.OnExpire => reason == ProjectileExpireReason.LifetimeExpired
                    || reason == ProjectileExpireReason.DistanceExpired,
                DetonationTrigger.Both => reason == ProjectileExpireReason.Impacted
                    || reason == ProjectileExpireReason.LifetimeExpired
                    || reason == ProjectileExpireReason.DistanceExpired,
                _ => false,
            };
        }

        public static bool SweepClosest(
            in CollisionWorld collisionWorld,
            float3 origin,
            float3 direction,
            float distance,
            float radius,
            in CollisionFilter filter,
            QueryInteraction queryInteraction,
            Entity ignoreOwner,
            Entity* ignoredEntities,
            int ignoredCount,
            out SweepHitResult result
        )
        {
            result = default;
            if (distance <= 1e-6f)
            {
                return false;
            }

            if (radius <= RaycastRadiusThreshold)
            {
                var input = new RaycastInput
                {
                    Start = origin,
                    End = origin + direction * distance,
                    Filter = filter,
                };
                var collector = new ClosestRayCollector(ignoreOwner, ignoredEntities, ignoredCount);
                collisionWorld.CastRay(input, ref collector);
                if (!collector.HasHit)
                {
                    return false;
                }

                var hit = collector.Hit;
                result = new SweepHitResult
                {
                    HasHit = true,
                    Entity = hit.Entity,
                    ColliderKey = hit.ColliderKey,
                    Position = hit.Position,
                    Normal = math.normalizesafe(hit.SurfaceNormal, -direction),
                    Fraction = hit.Fraction,
                    BelongsTo = GetBelongsToMask(in collisionWorld, hit.RigidBodyIndex, hit.ColliderKey),
                };
                return true;
            }
            else
            {
                var collector = new ClosestSphereCollector(ignoreOwner, ignoredEntities, ignoredCount);
                collisionWorld.SphereCastCustom(
                    origin,
                    radius,
                    direction,
                    distance,
                    ref collector,
                    filter,
                    queryInteraction
                );
                if (!collector.HasHit)
                {
                    return false;
                }

                var hit = collector.Hit;
                result = new SweepHitResult
                {
                    HasHit = true,
                    Entity = hit.Entity,
                    ColliderKey = hit.ColliderKey,
                    Position = hit.Position,
                    Normal = math.normalizesafe(hit.SurfaceNormal, -direction),
                    Fraction = hit.Fraction,
                    BelongsTo = GetBelongsToMask(in collisionWorld, hit.RigidBodyIndex, hit.ColliderKey),
                };
                return true;
            }
        }

        public static void OverlapSphereUnique(
            in CollisionWorld collisionWorld,
            float3 center,
            float radius,
            in CollisionFilter filter,
            ref NativeList<DistanceHit> results
        )
        {
            results.Clear();
            if (radius <= 1e-5f)
            {
                return;
            }

            var collector = new AllDistanceHitsCollector(radius, results);
            collisionWorld.OverlapSphereCustom(center, radius, ref collector, filter, QueryInteraction.Default);
            results = collector.Hits;
        }

        public static bool HasLineOfSight(
            in CollisionWorld collisionWorld,
            float3 origin,
            float3 targetPoint,
            Entity targetEntity,
            in CollisionFilter losFilter
        )
        {
            var delta = targetPoint - origin;
            var distSq = math.lengthsq(delta);
            if (distSq <= 1e-8f)
            {
                return true;
            }

            var input = new RaycastInput
            {
                Start = origin,
                End = targetPoint,
                Filter = losFilter,
            };

            var collector = new ClosestRayCollector(Entity.Null, null, 0);
            collisionWorld.CastRay(input, ref collector);
            if (!collector.HasHit)
            {
                return true;
            }

            return collector.Hit.Entity == targetEntity;
        }

        public static uint GetBelongsToMask(in CollisionWorld collisionWorld, int rigidBodyIndex, ColliderKey key)
        {
            if (rigidBodyIndex < 0 || rigidBodyIndex >= collisionWorld.NumBodies)
            {
                return 0u;
            }

            var body = collisionWorld.Bodies[rigidBodyIndex];
            if (!body.Collider.IsCreated)
            {
                return 0u;
            }

            return body.Collider.Value.GetCollisionFilter(key).BelongsTo;
        }

        private static bool IsIgnored(Entity candidate, Entity ignoreOwner, Entity* ignoredEntities, int ignoredCount)
        {
            if (ignoreOwner != Entity.Null && candidate == ignoreOwner)
            {
                return true;
            }

            for (var i = 0; i < ignoredCount; i++)
            {
                if (ignoredEntities[i] == candidate)
                {
                    return true;
                }
            }

            return false;
        }

        private struct ClosestRayCollector : ICollector<RaycastHit>
        {
            private readonly Entity _ignoreOwner;
            private readonly Entity* _ignoredEntities;
            private readonly int _ignoredCount;

            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits { get; private set; }
            public RaycastHit Hit;
            public bool HasHit => NumHits > 0;

            public ClosestRayCollector(Entity ignoreOwner, Entity* ignoredEntities, int ignoredCount)
            {
                _ignoreOwner = ignoreOwner;
                _ignoredEntities = ignoredEntities;
                _ignoredCount = ignoredCount;
                MaxFraction = 1f;
                NumHits = 0;
                Hit = default;
            }

            public bool AddHit(RaycastHit hit)
            {
                if (IsIgnored(hit.Entity, _ignoreOwner, _ignoredEntities, _ignoredCount))
                {
                    return false;
                }

                if (hit.Fraction < MaxFraction)
                {
                    MaxFraction = hit.Fraction;
                    Hit = hit;
                    NumHits = 1;
                    return true;
                }

                return false;
            }
        }

        private struct ClosestSphereCollector : ICollector<ColliderCastHit>
        {
            private readonly Entity _ignoreOwner;
            private readonly Entity* _ignoredEntities;
            private readonly int _ignoredCount;

            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits { get; private set; }
            public ColliderCastHit Hit;
            public bool HasHit => NumHits > 0;

            public ClosestSphereCollector(Entity ignoreOwner, Entity* ignoredEntities, int ignoredCount)
            {
                _ignoreOwner = ignoreOwner;
                _ignoredEntities = ignoredEntities;
                _ignoredCount = ignoredCount;
                MaxFraction = 1f;
                NumHits = 0;
                Hit = default;
            }

            public bool AddHit(ColliderCastHit hit)
            {
                if (IsIgnored(hit.Entity, _ignoreOwner, _ignoredEntities, _ignoredCount))
                {
                    return false;
                }

                if (hit.Fraction < MaxFraction)
                {
                    MaxFraction = hit.Fraction;
                    Hit = hit;
                    NumHits = 1;
                    return true;
                }

                return false;
            }
        }

        private struct AllDistanceHitsCollector : ICollector<DistanceHit>
        {
            public NativeList<DistanceHit> Hits;

            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; }
            public int NumHits => Hits.Length;

            public AllDistanceHitsCollector(float maxDistance, NativeList<DistanceHit> hits)
            {
                MaxFraction = maxDistance;
                Hits = hits;
            }

            public bool AddHit(DistanceHit hit)
            {
                for (var i = 0; i < Hits.Length; i++)
                {
                    if (Hits[i].Entity == hit.Entity)
                    {
                        if (hit.Distance < Hits[i].Distance)
                        {
                            Hits[i] = hit;
                        }

                        return false;
                    }
                }

                Hits.Add(hit);
                return true;
            }
        }
    }
}
