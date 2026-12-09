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
            BuildComponents(
                in desc,
                out var transform,
                out var motion,
                out var shape,
                out var lifetime,
                out var collision,
                out var meta
            );

            var needsHitHistory = collision.RemainingPierces > 0;
            Entity entity;
            if (prefab != Entity.Null)
            {
                entity = entityManager.Instantiate(prefab);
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
                SetOrAdd(
                    entityManager,
                    entity,
                    new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted }
                );
                entityManager.SetComponentEnabled<ProjectilePendingDestroy>(entity, false);

                if (needsHitHistory && !entityManager.HasBuffer<ProjectileHitHistory>(entity))
                {
                    entityManager.AddBuffer<ProjectileHitHistory>(entity);
                }

                return entity;
            }

            var archetype = CreateArchetype(entityManager, needsHitHistory);
            entity = entityManager.CreateEntity(archetype);
            entityManager.SetComponentData(entity, transform);
            entityManager.SetComponentData(entity, new LocalToWorld { Value = transform.ToMatrix() });
            entityManager.SetComponentData(entity, motion);
            entityManager.SetComponentData(entity, shape);
            entityManager.SetComponentData(entity, lifetime);
            entityManager.SetComponentData(entity, collision);
            entityManager.SetComponentData(entity, meta);
            entityManager.SetComponentData(
                entity,
                new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted }
            );
            entityManager.SetComponentEnabled<ProjectilePendingDestroy>(entity, false);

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

            if (collision.RemainingPierces > 0)
            {
                ecb.AddBuffer<ProjectileHitHistory>(entity);
            }

            return entity;
        }

        public static Entity Create(
            EntityCommandBuffer.ParallelWriter ecb,
            int sortKey,
            in ProjectileDesc desc,
            Entity prefab = default
        )
        {
            var entity = prefab != Entity.Null ? ecb.Instantiate(sortKey, prefab) : ecb.CreateEntity(sortKey);

            BuildComponents(
                in desc,
                out var transform,
                out var motion,
                out var shape,
                out var lifetime,
                out var collision,
                out var meta
            );

            ecb.AddComponent(sortKey, entity, transform);
            ecb.AddComponent(sortKey, entity, new LocalToWorld { Value = transform.ToMatrix() });
            ecb.AddComponent<ProjectileTag>(sortKey, entity);
            ecb.AddComponent(sortKey, entity, motion);
            ecb.AddComponent(sortKey, entity, shape);
            ecb.AddComponent(sortKey, entity, lifetime);
            ecb.AddComponent(sortKey, entity, collision);
            ecb.AddComponent(sortKey, entity, meta);
            ecb.AddComponent(
                sortKey,
                entity,
                new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted }
            );
            ecb.SetComponentEnabled<ProjectilePendingDestroy>(sortKey, entity, false);

            if (collision.RemainingPierces > 0)
            {
                ecb.AddBuffer<ProjectileHitHistory>(sortKey, entity);
            }

            return entity;
        }

        public static Entity SpawnFromPrefab(
            EntityManager entityManager,
            Entity prefab,
            float3 position,
            quaternion rotation,
            Entity owner = default,
            Entity sourceEntity = default,
            Entity payloadEntity = default,
            bool overrideVelocity = false,
            float3 velocityOverride = default
        )
        {
            var entity = entityManager.Instantiate(prefab);
            var safePos = ProjectileSweepKernel.SanitizeFinite(position, float3.zero);
            var safeRot = math.all(math.isfinite(rotation.value)) ? math.normalizesafe(rotation) : quaternion.identity;

            var scale = 1f;
            if (entityManager.HasComponent<LocalTransform>(entity))
            {
                scale = entityManager.GetComponentData<LocalTransform>(entity).Scale;
            }

            if (entityManager.HasComponent<ProjectileShape>(entity))
            {
                var shape = entityManager.GetComponentData<ProjectileShape>(entity);
                if (shape.SyncTransformScale != 0)
                {
                    scale = math.max(0f, shape.Radius * 2f);
                }
            }

            var transform = LocalTransform.FromPositionRotationScale(safePos, safeRot, scale);
            SetOrAdd(entityManager, entity, transform);
            SetOrAdd(entityManager, entity, new LocalToWorld { Value = transform.ToMatrix() });

            if (entityManager.HasComponent<ProjectileMotion>(entity))
            {
                var motion = entityManager.GetComponentData<ProjectileMotion>(entity);
                if (overrideVelocity)
                {
                    motion.Velocity = ProjectileSweepKernel.SanitizeFinite(velocityOverride, float3.zero);
                }
                else
                {
                    var speed = math.length(motion.Velocity);
                    motion.Velocity = math.mul(safeRot, new float3(0f, 0f, 1f)) * speed;
                }

                entityManager.SetComponentData(entity, motion);
            }

            if (entityManager.HasComponent<ProjectileMeta>(entity))
            {
                var meta = entityManager.GetComponentData<ProjectileMeta>(entity);
                if (owner != Entity.Null)
                {
                    meta.Owner = owner;
                }

                if (sourceEntity != Entity.Null)
                {
                    meta.SourceEntity = sourceEntity;
                }

                if (payloadEntity != Entity.Null)
                {
                    meta.PayloadEntity = payloadEntity;
                }

                entityManager.SetComponentData(entity, meta);
            }

            if (entityManager.HasComponent<ProjectilePendingDestroy>(entity))
            {
                entityManager.SetComponentEnabled<ProjectilePendingDestroy>(entity, false);
            }

            return entity;
        }

        public static Entity SpawnFromPrefab(
            EntityCommandBuffer ecb,
            Entity prefab,
            float3 position,
            quaternion rotation,
            float scale = 1f
        )
        {
            var entity = ecb.Instantiate(prefab);
            var safePos = ProjectileSweepKernel.SanitizeFinite(position, float3.zero);
            var safeRot = math.all(math.isfinite(rotation.value)) ? math.normalizesafe(rotation) : quaternion.identity;
            var safeScale = math.max(0f, ProjectileSweepKernel.SanitizeFinite(scale, 1f));
            var transform = LocalTransform.FromPositionRotationScale(safePos, safeRot, safeScale);
            ecb.SetComponent(entity, transform);
            ecb.SetComponent(entity, new LocalToWorld { Value = transform.ToMatrix() });
            return entity;
        }

        public static Entity SpawnFromPrefab(
            EntityCommandBuffer.ParallelWriter ecb,
            int sortKey,
            Entity prefab,
            float3 position,
            quaternion rotation,
            float scale = 1f
        )
        {
            var entity = ecb.Instantiate(sortKey, prefab);
            var safePos = ProjectileSweepKernel.SanitizeFinite(position, float3.zero);
            var safeRot = math.all(math.isfinite(rotation.value)) ? math.normalizesafe(rotation) : quaternion.identity;
            var safeScale = math.max(0f, ProjectileSweepKernel.SanitizeFinite(scale, 1f));
            var transform = LocalTransform.FromPositionRotationScale(safePos, safeRot, safeScale);
            ecb.SetComponent(sortKey, entity, transform);
            ecb.SetComponent(sortKey, entity, new LocalToWorld { Value = transform.ToMatrix() });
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

        public static void AddHoming(
            EntityCommandBuffer.ParallelWriter ecb,
            int sortKey,
            Entity entity,
            in ProjectileHomingDesc homing
        )
        {
            ecb.AddComponent(sortKey, entity, BuildHoming(in homing));
            ecb.SetComponentEnabled<ProjectileHoming>(sortKey, entity, true);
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

        public static void AddDetonation(
            EntityCommandBuffer.ParallelWriter ecb,
            int sortKey,
            Entity entity,
            in ProjectileDetonationDesc detonation
        )
        {
            ecb.AddComponent(sortKey, entity, BuildDetonation(in detonation));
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

        public static void RequestDestroy(EntityCommandBuffer.ParallelWriter ecb, int sortKey, Entity entity)
        {
            if (entity == Entity.Null)
            {
                return;
            }

            ecb.SetComponent(sortKey, entity, new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Manual });
            ecb.SetComponentEnabled<ProjectilePendingDestroy>(sortKey, entity, true);
        }

        public static bool TryGetSingletonEntity(EntityManager entityManager, out Entity singletonEntity)
        {
            using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<ProjectileEventSingleton>());
            if (query.IsEmptyIgnoreFilter)
            {
                singletonEntity = Entity.Null;
                return false;
            }

            singletonEntity = query.GetSingletonEntity();
            return true;
        }

        public static Entity EnsureSingleton(EntityManager entityManager)
        {
            if (TryGetSingletonEntity(entityManager, out var existing))
            {
                return existing;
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

        private static EntityArchetype CreateArchetype(EntityManager entityManager, bool withHitHistory)
        {
            if (withHitHistory)
            {
                return entityManager.CreateArchetype(
                    ComponentType.ReadWrite<LocalTransform>(),
                    ComponentType.ReadWrite<LocalToWorld>(),
                    ComponentType.ReadWrite<ProjectileTag>(),
                    ComponentType.ReadWrite<ProjectileMotion>(),
                    ComponentType.ReadWrite<ProjectileShape>(),
                    ComponentType.ReadWrite<ProjectileLifetime>(),
                    ComponentType.ReadWrite<ProjectileCollision>(),
                    ComponentType.ReadWrite<ProjectileMeta>(),
                    ComponentType.ReadWrite<ProjectilePendingDestroy>(),
                    ComponentType.ReadWrite<ProjectileHitHistory>()
                );
            }

            return entityManager.CreateArchetype(
                ComponentType.ReadWrite<LocalTransform>(),
                ComponentType.ReadWrite<LocalToWorld>(),
                ComponentType.ReadWrite<ProjectileTag>(),
                ComponentType.ReadWrite<ProjectileMotion>(),
                ComponentType.ReadWrite<ProjectileShape>(),
                ComponentType.ReadWrite<ProjectileLifetime>(),
                ComponentType.ReadWrite<ProjectileCollision>(),
                ComponentType.ReadWrite<ProjectileMeta>(),
                ComponentType.ReadWrite<ProjectilePendingDestroy>()
            );
        }

        private static ProjectileHoming BuildHoming(in ProjectileHomingDesc homing)
        {
            return new ProjectileHoming
            {
                TargetEntity = homing.TargetEntity,
                TargetPosition = ProjectileSweepKernel.SanitizeFinite(homing.TargetPosition, float3.zero),
                TurnRateRadians = math.max(0f, ProjectileSweepKernel.SanitizeFinite(homing.TurnRateRadians, 0f)),
                ActivationDelay = math.max(0f, ProjectileSweepKernel.SanitizeFinite(homing.ActivationDelay, 0f)),
                MaxLockAngleRadians = math.max(
                    0f,
                    ProjectileSweepKernel.SanitizeFinite(homing.MaxLockAngleRadians, 0f)
                ),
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
                Radius = math.max(0f, ProjectileSweepKernel.SanitizeFinite(detonation.Radius, 0f)),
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
            var position = ProjectileSweepKernel.SanitizeFinite(desc.Position, float3.zero);
            var velocity = ProjectileSweepKernel.SanitizeFinite(desc.Velocity, float3.zero);
            var gravity = ProjectileSweepKernel.SanitizeFinite(desc.Gravity, float3.zero);

            var rotation = quaternion.identity;
            if (desc.OrientToVelocity && math.lengthsq(velocity) > 1e-8f)
            {
                rotation = ComputeRotation(velocity, quaternion.identity);
            }

            var radius = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.Radius, 0f));
            var growthRate = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.RadiusGrowthRate, 0f));
            var rawTargetRadius = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.TargetRadius, radius));
            var targetRadius = growthRate > 0f ? rawTargetRadius : (rawTargetRadius > 0f ? rawTargetRadius : radius);
            var scale = desc.SyncTransformScale ? math.max(0f, radius * 2f) : 1f;

            transform = LocalTransform.FromPositionRotationScale(position, rotation, scale);

            motion = new ProjectileMotion
            {
                Velocity = velocity,
                Gravity = gravity,
                Drag = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.Drag, 0f)),
                MaxSpeed = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.MaxSpeed, 0f)),
                Flags = desc.OrientToVelocity ? ProjectileMotion.FlagOrientToVelocity : (byte)0,
            };

            shape = new ProjectileShape
            {
                Radius = radius,
                TargetRadius = targetRadius,
                RadiusGrowthRate = growthRate,
                InitialRadius = radius,
                SyncTransformScale = desc.SyncTransformScale ? (byte)1 : (byte)0,
            };

            lifetime = new ProjectileLifetime
            {
                ElapsedTime = 0f,
                MaxLifetime = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.MaxLifetime, 0f)),
                TraveledDistance = 0f,
                MaxDistance = math.max(0f, ProjectileSweepKernel.SanitizeFinite(desc.MaxDistance, 0f)),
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
                Restitution = math.clamp(ProjectileSweepKernel.SanitizeFinite(desc.Restitution, 0f), 0f, 1f),
                BounceDamping = math.clamp(ProjectileSweepKernel.SanitizeFinite(desc.BounceDamping, 0f), 0f, 1f),
                PierceSpeedRetention = math.clamp(
                    ProjectileSweepKernel.SanitizeFinite(desc.PierceSpeedRetention, 1f),
                    0f,
                    1f
                ),
            };

            meta = new ProjectileMeta
            {
                Owner = desc.Owner,
                SourceEntity = desc.SourceEntity,
                PayloadEntity = desc.PayloadEntity,
                IgnoreOwnerRemainingTime = math.max(
                    0f,
                    ProjectileSweepKernel.SanitizeFinite(desc.IgnoreOwnerDuration, 0f)
                ),
                Faction = desc.Faction,
                PayloadId = desc.PayloadId,
            };
        }

        internal static quaternion ComputeRotation(float3 velocity, quaternion fallback)
        {
            if (!ProjectileSweepKernel.IsFinite(velocity))
            {
                return fallback;
            }

            var lenSq = math.lengthsq(velocity);
            if (!(lenSq > 1e-10f))
            {
                return fallback;
            }

            var forward = velocity * math.rsqrt(lenSq);
            var up = math.abs(math.dot(forward, math.up())) > 0.999f ? new float3(0f, 0f, 1f) : math.up();
            return quaternion.LookRotationSafe(forward, up);
        }
    }
}
