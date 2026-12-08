using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Projectiles
{
    public static class ProjectileFactory
    {
        public static Entity Create(EntityManager entityManager, in ProjectileDesc desc, Entity prefab = default)
        {
            Entity entity;
            if (prefab != Entity.Null)
            {
                entity = entityManager.Instantiate(prefab);
            }
            else
            {
                entity = entityManager.CreateEntity();
            }

            BuildComponents(
                in desc,
                out var transform,
                out var motion,
                out var shape,
                out var lifetime,
                out var collision,
                out var meta
            );

            SetOrAdd(entityManager, entity, transform);
            SetOrAdd(entityManager, entity, new LocalToWorld { Value = transform.ToMatrix() });
            if (!entityManager.HasComponent<ProjectileTag>(entity))
            {
                entityManager.AddComponent<ProjectileTag>(entity);
            }

            SetOrAdd(entityManager, entity, motion);
            SetOrAdd(entityManager, entity, shape);
            SetOrAdd(entityManager, entity, lifetime);
            SetOrAdd(entityManager, entity, collision);
            SetOrAdd(entityManager, entity, meta);
            SetOrAdd(entityManager, entity, new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted });
            entityManager.SetComponentEnabled<ProjectilePendingDestroy>(entity, false);

            if (!entityManager.HasBuffer<ProjectileHitHistory>(entity))
            {
                entityManager.AddBuffer<ProjectileHitHistory>(entity);
            }

            return entity;
        }

        public static Entity Create(EntityCommandBuffer ecb, in ProjectileDesc desc, Entity prefab = default)
        {
            var entity = prefab != Entity.Null ? ecb.Instantiate(prefab) : ecb.CreateEntity();

            BuildComponents(
                in desc,
                out var transform,
                out var motion,
                out var shape,
                out var lifetime,
                out var collision,
                out var meta
            );

            ecb.AddComponent(entity, transform);
            ecb.AddComponent(entity, new LocalToWorld { Value = transform.ToMatrix() });
            ecb.AddComponent<ProjectileTag>(entity);
            ecb.AddComponent(entity, motion);
            ecb.AddComponent(entity, shape);
            ecb.AddComponent(entity, lifetime);
            ecb.AddComponent(entity, collision);
            ecb.AddComponent(entity, meta);
            ecb.AddComponent(entity, new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted });
            ecb.SetComponentEnabled<ProjectilePendingDestroy>(entity, false);
            ecb.AddBuffer<ProjectileHitHistory>(entity);

            return entity;
        }

        public static void AddHoming(EntityManager entityManager, Entity entity, in ProjectileHomingDesc homing)
        {
            var comp = BuildHoming(in homing);
            SetOrAdd(entityManager, entity, comp);
            entityManager.SetComponentEnabled<ProjectileHoming>(entity, true);
        }

        public static void AddHoming(EntityCommandBuffer ecb, Entity entity, in ProjectileHomingDesc homing)
        {
            ecb.AddComponent(entity, BuildHoming(in homing));
            ecb.SetComponentEnabled<ProjectileHoming>(entity, true);
        }

        public static void AddDetonation(
            EntityManager entityManager,
            Entity entity,
            in ProjectileDetonationDesc detonation
        )
        {
            SetOrAdd(entityManager, entity, BuildDetonation(in detonation));
        }

        public static void AddDetonation(EntityCommandBuffer ecb, Entity entity, in ProjectileDetonationDesc detonation)
        {
            ecb.AddComponent(entity, BuildDetonation(in detonation));
        }

        public static void EnqueueBeam(EntityManager entityManager, in ProjectileBeamRequest request)
        {
            var singleton = EnsureSingleton(entityManager);
            var buffer = entityManager.GetBuffer<ProjectileBeamRequest>(singleton);
            buffer.Add(request);
        }

        public static void EnqueueBeam(DynamicBuffer<ProjectileBeamRequest> buffer, in ProjectileBeamRequest request)
        {
            buffer.Add(request);
        }

        public static void RequestDestroy(EntityManager entityManager, Entity entity)
        {
            if (entity == Entity.Null || !entityManager.Exists(entity))
            {
                return;
            }

            if (entityManager.HasComponent<ProjectilePendingDestroy>(entity))
            {
                entityManager.SetComponentData(
                    entity,
                    new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Manual }
                );
                entityManager.SetComponentEnabled<ProjectilePendingDestroy>(entity, true);
            }
        }

        public static void RequestDestroy(EntityCommandBuffer ecb, Entity entity)
        {
            if (entity == Entity.Null)
            {
                return;
            }

            ecb.SetComponent(entity, new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Manual });
            ecb.SetComponentEnabled<ProjectilePendingDestroy>(entity, true);
        }

        public static Entity EnsureSingleton(EntityManager entityManager)
        {
            using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<ProjectileEventSingleton>());
            if (!query.IsEmptyIgnoreFilter)
            {
                return query.GetSingletonEntity();
            }

            var entity = entityManager.CreateEntity();
            entityManager.AddComponent<ProjectileEventSingleton>(entity);
            entityManager.AddComponentData(entity, ProjectileTimeScale.Default);
            entityManager.AddBuffer<ProjectileBeamRequest>(entity);
            entityManager.AddBuffer<ProjectileHitEvent>(entity);
            entityManager.AddBuffer<ProjectileExpiredEvent>(entity);
            entityManager.AddBuffer<ProjectileBeamSegment>(entity);
            return entity;
        }

        private static ProjectileHoming BuildHoming(in ProjectileHomingDesc homing)
        {
            return new ProjectileHoming
            {
                TargetEntity = homing.TargetEntity,
                TargetPosition = homing.TargetPosition,
                TurnRateRadians = math.max(0f, homing.TurnRateRadians),
                ActivationDelay = math.max(0f, homing.ActivationDelay),
                MaxLockAngleRadians = math.max(0f, homing.MaxLockAngleRadians),
                LoseTargetBehavior = homing.LoseTargetBehavior,
            };
        }

        private static ProjectileDetonation BuildDetonation(in ProjectileDetonationDesc detonation)
        {
            var filter = ProjectileDesc.IsEmptyFilter(in detonation.Filter)
                ? CollisionFilter.Default
                : detonation.Filter;
            var losFilter = ProjectileDesc.IsEmptyFilter(in detonation.LineOfSightFilter)
                ? CollisionFilter.Default
                : detonation.LineOfSightFilter;

            return new ProjectileDetonation
            {
                Trigger = detonation.Trigger,
                Radius = math.max(0f, detonation.Radius),
                Filter = filter,
                RequireLineOfSight = detonation.RequireLineOfSight ? (byte)1 : (byte)0,
                LineOfSightFilter = losFilter,
            };
        }

        private static void SetOrAdd<T>(EntityManager entityManager, Entity entity, in T value)
            where T : unmanaged, IComponentData
        {
            if (entityManager.HasComponent<T>(entity))
            {
                entityManager.SetComponentData(entity, value);
            }
            else
            {
                entityManager.AddComponentData(entity, value);
            }
        }

        internal static void BuildComponents(
            in ProjectileDesc desc,
            out LocalTransform transform,
            out ProjectileMotion motion,
            out ProjectileShape shape,
            out ProjectileLifetime lifetime,
            out ProjectileCollision collision,
            out ProjectileMeta meta
        )
        {
            var rotation = quaternion.identity;
            if (desc.OrientToVelocity && math.lengthsq(desc.Velocity) > 1e-8f)
            {
                rotation = ComputeRotation(desc.Velocity, quaternion.identity);
            }

            var radius = math.max(0f, desc.Radius);
            var targetRadius = desc.TargetRadius > 0f ? desc.TargetRadius : radius;
            var scale = desc.SyncTransformScale && radius > 1e-4f ? radius * 2f : 1f;

            transform = LocalTransform.FromPositionRotationScale(desc.Position, rotation, scale);

            motion = new ProjectileMotion
            {
                Velocity = desc.Velocity,
                Gravity = desc.Gravity,
                Drag = math.max(0f, desc.Drag),
                MaxSpeed = math.max(0f, desc.MaxSpeed),
                Flags = desc.OrientToVelocity ? ProjectileMotion.FlagOrientToVelocity : (byte)0,
            };

            shape = new ProjectileShape
            {
                Radius = radius,
                TargetRadius = targetRadius,
                RadiusGrowthRate = math.max(0f, desc.RadiusGrowthRate),
                InitialRadius = radius,
                SyncTransformScale = desc.SyncTransformScale ? (byte)1 : (byte)0,
            };

            lifetime = new ProjectileLifetime
            {
                ElapsedTime = 0f,
                MaxLifetime = math.max(0f, desc.MaxLifetime),
                TraveledDistance = 0f,
                MaxDistance = math.max(0f, desc.MaxDistance),
            };

            var filter = ProjectileDesc.IsEmptyFilter(in desc.CollisionFilter)
                ? CollisionFilter.Default
                : desc.CollisionFilter;

            collision = new ProjectileCollision
            {
                Filter = filter,
                QueryInteraction = desc.QueryInteraction,
                BounceLayerMask = desc.BounceLayerMask,
                PierceLayerMask = desc.PierceLayerMask,
                RemainingBounces = math.max(0, desc.MaxBounces),
                RemainingPierces = math.max(0, desc.MaxPierces),
                BounceCount = 0,
                PierceCount = 0,
                Restitution = math.clamp(desc.Restitution, 0f, 2f),
                BounceDamping = math.clamp(desc.BounceDamping, 0f, 1f),
                PierceSpeedRetention = math.clamp(desc.PierceSpeedRetention, 0f, 1f),
            };

            meta = new ProjectileMeta
            {
                Owner = desc.Owner,
                SourceEntity = desc.SourceEntity,
                PayloadEntity = desc.PayloadEntity,
                IgnoreOwnerRemainingTime = math.max(0f, desc.IgnoreOwnerDuration),
                Faction = desc.Faction,
                PayloadId = desc.PayloadId,
            };
        }

        internal static quaternion ComputeRotation(float3 velocity, quaternion fallback)
        {
            var lenSq = math.lengthsq(velocity);
            if (lenSq <= 1e-10f)
            {
                return fallback;
            }

            var forward = velocity * math.rsqrt(lenSq);
            var up = math.abs(math.dot(forward, math.up())) > 0.999f ? new float3(0f, 0f, 1f) : math.up();
            return quaternion.LookRotationSafe(forward, up);
        }
    }
}
