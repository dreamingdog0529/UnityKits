using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;

namespace UnityKits.Projectiles
{
    [UpdateInGroup(typeof(AfterPhysicsSystemGroup))]
    public partial class ProjectileSystemGroup : ComponentSystemGroup { }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileDetonationAndFlushSystem))]
    public partial class ProjectileEventConsumptionSystemGroup : ComponentSystemGroup { }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [BurstCompile]
    public partial struct ProjectileBeginStepSystem : ISystem
    {
        private BufferLookup<ProjectileHitEvent> _hitBufferLookup;
        private BufferLookup<ProjectileExpiredEvent> _expiredBufferLookup;
        private BufferLookup<ProjectileBeamSegment> _segmentBufferLookup;

        public void OnCreate(ref SystemState state)
        {
            ProjectileFactory.EnsureSingleton(state.EntityManager);
            _hitBufferLookup = state.GetBufferLookup<ProjectileHitEvent>(false);
            _expiredBufferLookup = state.GetBufferLookup<ProjectileExpiredEvent>(false);
            _segmentBufferLookup = state.GetBufferLookup<ProjectileBeamSegment>(false);
            state.RequireForUpdate<ProjectileEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            _hitBufferLookup.Update(ref state);
            _expiredBufferLookup.Update(ref state);
            _segmentBufferLookup.Update(ref state);

            var clearJob = new ClearEventBuffersJob
            {
                SingletonEntity = singletonEntity,
                HitBufferLookup = _hitBufferLookup,
                ExpiredBufferLookup = _expiredBufferLookup,
                SegmentBufferLookup = _segmentBufferLookup,
            };
            state.Dependency = clearJob.Schedule(state.Dependency);
        }

        [BurstCompile]
        private struct ClearEventBuffersJob : IJob
        {
            public Entity SingletonEntity;
            public BufferLookup<ProjectileHitEvent> HitBufferLookup;
            public BufferLookup<ProjectileExpiredEvent> ExpiredBufferLookup;
            public BufferLookup<ProjectileBeamSegment> SegmentBufferLookup;

            public void Execute()
            {
                HitBufferLookup[SingletonEntity].Clear();
                ExpiredBufferLookup[SingletonEntity].Clear();
                SegmentBufferLookup[SingletonEntity].Clear();
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileBeginStepSystem))]
    [UpdateBefore(typeof(ProjectileStepAndSweepSystem))]
    [BurstCompile]
    public partial struct ProjectileShapeAndHomingSystem : ISystem
    {
        private ComponentLookup<LocalTransform> _transformLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _transformLookup = state.GetComponentLookup<LocalTransform>(true);
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<ProjectileTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var timeScale = SystemAPI.GetComponent<ProjectileTimeScale>(singletonEntity);
            var safeScale = math.max(0f, ProjectileSweepKernel.SanitizeFinite(timeScale.Scale, 0f));
            var dt = timeScale.IsPaused ? 0f : SystemAPI.Time.DeltaTime * safeScale;
            if (!ProjectileSweepKernel.IsFinite(dt) || !(dt > 0f))
            {
                return;
            }

            var shapeJob = new UpdateShapeJob { DeltaTime = dt };
            state.Dependency = shapeJob.ScheduleParallel(state.Dependency);

            _transformLookup.Update(ref state);
            var homingJob = new UpdateHomingJob { DeltaTime = dt, TransformLookup = _transformLookup };
            state.Dependency = homingJob.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag))]
        [WithDisabled(typeof(ProjectilePendingDestroy))]
        private partial struct UpdateShapeJob : IJobEntity
        {
            public float DeltaTime;

            public void Execute(ref ProjectileShape shape, ref LocalTransform transform)
            {
                if (
                    !ProjectileSweepKernel.IsFinite(shape.Radius)
                    || !ProjectileSweepKernel.IsFinite(shape.TargetRadius)
                    || !ProjectileSweepKernel.IsFinite(shape.RadiusGrowthRate)
                )
                {
                    return;
                }

                if (shape.RadiusGrowthRate > 0f)
                {
                    var diff = shape.TargetRadius - shape.Radius;
                    var maxStep = shape.RadiusGrowthRate * DeltaTime;
                    if (math.abs(diff) <= maxStep)
                    {
                        shape.Radius = shape.TargetRadius;
                    }
                    else
                    {
                        shape.Radius += math.sign(diff) * maxStep;
                    }
                }

                shape.Radius = math.max(0f, shape.Radius);
                if (shape.SyncTransformScale != 0)
                {
                    transform.Scale = math.max(0f, shape.Radius * 2f);
                }
            }
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag))]
        [WithDisabled(typeof(ProjectilePendingDestroy))]
        private partial struct UpdateHomingJob : IJobEntity
        {
            public float DeltaTime;

            [ReadOnly]
            public ComponentLookup<LocalTransform> TransformLookup;

            public void Execute(
                in LocalTransform transform,
                in ProjectileLifetime lifetime,
                ref ProjectileMotion motion,
                ref ProjectileHoming homing,
                EnabledRefRW<ProjectileHoming> homingEnabled
            )
            {
                if (
                    !ProjectileSweepKernel.IsFinite(transform.Position)
                    || !ProjectileSweepKernel.IsFinite(motion.Velocity)
                    || !ProjectileSweepKernel.IsFinite(homing.TargetPosition)
                    || !ProjectileSweepKernel.IsFinite(homing.TurnRateRadians)
                    || !ProjectileSweepKernel.IsFinite(homing.ActivationDelay)
                    || !ProjectileSweepKernel.IsFinite(homing.MaxLockAngleRadians)
                )
                {
                    homingEnabled.ValueRW = false;
                    return;
                }

                if (lifetime.ElapsedTime < homing.ActivationDelay)
                {
                    return;
                }

                if (homing.TargetEntity != Entity.Null)
                {
                    if (TransformLookup.TryGetComponent(homing.TargetEntity, out var targetTransform))
                    {
                        if (!ProjectileSweepKernel.IsFinite(targetTransform.Position))
                        {
                            homingEnabled.ValueRW = false;
                            return;
                        }

                        homing.TargetPosition = targetTransform.Position;
                    }
                    else
                    {
                        homing.TargetEntity = Entity.Null;
                        if (homing.LoseTargetBehavior == HomingLostBehavior.ContinueStraight)
                        {
                            homingEnabled.ValueRW = false;
                            return;
                        }
                    }
                }

                var toTarget = homing.TargetPosition - transform.Position;
                var toTargetLenSq = math.lengthsq(toTarget);
                if (!(toTargetLenSq > 1e-6f))
                {
                    if (homing.TargetEntity == Entity.Null)
                    {
                        homingEnabled.ValueRW = false;
                    }

                    return;
                }

                var speedSq = math.lengthsq(motion.Velocity);
                if (!(speedSq > ProjectileSweepKernel.MinDirectionLengthSq))
                {
                    return;
                }

                var speed = math.sqrt(speedSq);
                var currentDir = motion.Velocity / speed;
                var targetDir = toTarget * math.rsqrt(toTargetLenSq);

                if (homing.MaxLockAngleRadians > 0f)
                {
                    var cosAngle = math.clamp(math.dot(currentDir, targetDir), -1f, 1f);
                    var angle = math.acos(cosAngle);
                    if (angle > homing.MaxLockAngleRadians)
                    {
                        homingEnabled.ValueRW = false;
                        return;
                    }
                }

                var newDir = ProjectileSweepKernel.RotateDirectionTowards(
                    currentDir,
                    targetDir,
                    homing.TurnRateRadians * DeltaTime
                );
                motion.Velocity = newDir * speed;
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileShapeAndHomingSystem))]
    [BurstCompile]
    public partial struct ProjectileStepAndSweepSystem : ISystem
    {
        private BufferLookup<ProjectileHitEvent> _hitBufferLookup;
        private BufferLookup<ProjectileExpiredEvent> _expiredBufferLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _hitBufferLookup = state.GetBufferLookup<ProjectileHitEvent>(false);
            _expiredBufferLookup = state.GetBufferLookup<ProjectileExpiredEvent>(false);
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
            state.RequireForUpdate<ProjectileTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var timeScale = SystemAPI.GetComponent<ProjectileTimeScale>(singletonEntity);
            var safeScale = math.max(0f, ProjectileSweepKernel.SanitizeFinite(timeScale.Scale, 0f));
            var dt = timeScale.IsPaused ? 0f : SystemAPI.Time.DeltaTime * safeScale;

            var hitQueue = new NativeQueue<ProjectileHitEvent>(Allocator.TempJob);
            var expiredQueue = new NativeQueue<ProjectileExpiredEvent>(Allocator.TempJob);

            var manualExpiredJob = new EmitManualExpiredJob { ExpiredWriter = expiredQueue.AsParallelWriter() };
            var handle = manualExpiredJob.ScheduleParallel(state.Dependency);

            if (ProjectileSweepKernel.IsFinite(dt) && dt > 0f)
            {
                var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();
                var noHistoryJob = new StepAndSweepNoHistoryJob
                {
                    DeltaTime = dt,
                    CollisionWorld = physicsWorld.CollisionWorld,
                    HitWriter = hitQueue.AsParallelWriter(),
                    ExpiredWriter = expiredQueue.AsParallelWriter(),
                };
                var withHistoryJob = new StepAndSweepWithHistoryJob
                {
                    DeltaTime = dt,
                    CollisionWorld = physicsWorld.CollisionWorld,
                    HitWriter = hitQueue.AsParallelWriter(),
                    ExpiredWriter = expiredQueue.AsParallelWriter(),
                };
                var h1 = noHistoryJob.ScheduleParallel(handle);
                var h2 = withHistoryJob.ScheduleParallel(handle);
                handle = JobHandle.CombineDependencies(h1, h2);
            }

            _hitBufferLookup.Update(ref state);
            _expiredBufferLookup.Update(ref state);
            var flushJob = new FlushEventsJob
            {
                SingletonEntity = singletonEntity,
                HitQueue = hitQueue,
                ExpiredQueue = expiredQueue,
                HitBufferLookup = _hitBufferLookup,
                ExpiredBufferLookup = _expiredBufferLookup,
            };
            handle = flushJob.Schedule(handle);
            handle = hitQueue.Dispose(handle);
            handle = expiredQueue.Dispose(handle);
            state.Dependency = handle;
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag), typeof(ProjectilePendingDestroy))]
        private partial struct EmitManualExpiredJob : IJobEntity
        {
            public NativeQueue<ProjectileExpiredEvent>.ParallelWriter ExpiredWriter;

            public void Execute(
                Entity entity,
                in LocalTransform transform,
                in ProjectileMotion motion,
                in ProjectileMeta meta,
                in ProjectilePendingDestroy pending
            )
            {
                ExpiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = transform.Position,
                        LastVelocity = motion.Velocity,
                        Reason = pending.Reason,
                    }
                );
            }
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag))]
        [WithDisabled(typeof(ProjectilePendingDestroy))]
        [WithNone(typeof(ProjectileHitHistory))]
        private partial struct StepAndSweepNoHistoryJob : IJobEntity
        {
            public float DeltaTime;

            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public NativeQueue<ProjectileHitEvent>.ParallelWriter HitWriter;
            public NativeQueue<ProjectileExpiredEvent>.ParallelWriter ExpiredWriter;

            public void Execute(
                Entity entity,
                ref LocalTransform transform,
                ref ProjectileMotion motion,
                in ProjectileShape shape,
                ref ProjectileLifetime lifetime,
                ref ProjectileCollision collision,
                ref ProjectileMeta meta,
                ref ProjectilePendingDestroy pendingDestroy,
                EnabledRefRW<ProjectilePendingDestroy> pendingDestroyEnabled
            )
            {
                DynamicBuffer<ProjectileHitHistory> unusedHistory = default;
                ExecuteStep(
                    DeltaTime,
                    in CollisionWorld,
                    ref HitWriter,
                    ref ExpiredWriter,
                    entity,
                    ref transform,
                    ref motion,
                    in shape,
                    ref lifetime,
                    ref collision,
                    ref meta,
                    ref pendingDestroy,
                    ref pendingDestroyEnabled,
                    false,
                    ref unusedHistory
                );
            }
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag))]
        [WithDisabled(typeof(ProjectilePendingDestroy))]
        private partial struct StepAndSweepWithHistoryJob : IJobEntity
        {
            public float DeltaTime;

            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public NativeQueue<ProjectileHitEvent>.ParallelWriter HitWriter;
            public NativeQueue<ProjectileExpiredEvent>.ParallelWriter ExpiredWriter;

            public void Execute(
                Entity entity,
                ref LocalTransform transform,
                ref ProjectileMotion motion,
                in ProjectileShape shape,
                ref ProjectileLifetime lifetime,
                ref ProjectileCollision collision,
                ref ProjectileMeta meta,
                ref ProjectilePendingDestroy pendingDestroy,
                EnabledRefRW<ProjectilePendingDestroy> pendingDestroyEnabled,
                DynamicBuffer<ProjectileHitHistory> hitHistory
            )
            {
                ExecuteStep(
                    DeltaTime,
                    in CollisionWorld,
                    ref HitWriter,
                    ref ExpiredWriter,
                    entity,
                    ref transform,
                    ref motion,
                    in shape,
                    ref lifetime,
                    ref collision,
                    ref meta,
                    ref pendingDestroy,
                    ref pendingDestroyEnabled,
                    true,
                    ref hitHistory
                );
            }
        }

        private static void ExecuteStep(
            float deltaTime,
            in CollisionWorld collisionWorld,
            ref NativeQueue<ProjectileHitEvent>.ParallelWriter hitWriter,
            ref NativeQueue<ProjectileExpiredEvent>.ParallelWriter expiredWriter,
            Entity entity,
            ref LocalTransform transform,
            ref ProjectileMotion motion,
            in ProjectileShape shape,
            ref ProjectileLifetime lifetime,
            ref ProjectileCollision collision,
            ref ProjectileMeta meta,
            ref ProjectilePendingDestroy pendingDestroy,
            ref EnabledRefRW<ProjectilePendingDestroy> pendingDestroyEnabled,
            bool hasHitHistory,
            ref DynamicBuffer<ProjectileHitHistory> hitHistory
        )
        {
            if (
                !ProjectileSweepKernel.IsFinite(transform.Position)
                || !ProjectileSweepKernel.IsFinite(motion.Velocity)
                || !ProjectileSweepKernel.IsFinite(motion.Gravity)
                || !ProjectileSweepKernel.IsFinite(motion.Drag)
                || !ProjectileSweepKernel.IsFinite(motion.MaxSpeed)
                || !ProjectileSweepKernel.IsFinite(shape.Radius)
                || !ProjectileSweepKernel.IsFinite(deltaTime)
            )
            {
                var safePos = ProjectileSweepKernel.SanitizeFinite(transform.Position, float3.zero);
                var safeVel = ProjectileSweepKernel.SanitizeFinite(motion.Velocity, float3.zero);
                expiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = safePos,
                        LastVelocity = safeVel,
                        Reason = ProjectileExpireReason.Manual,
                    }
                );
                pendingDestroy.Reason = ProjectileExpireReason.Manual;
                pendingDestroy.HasDetonationOrigin = 0;
                pendingDestroy.DetonationOrigin = float3.zero;
                pendingDestroyEnabled.ValueRW = true;
                return;
            }

            var ignoreOwner = meta.IgnoreOwnerRemainingTime > 0f ? meta.Owner : Entity.Null;
            if (meta.IgnoreOwnerRemainingTime > 0f)
            {
                meta.IgnoreOwnerRemainingTime = math.max(0f, meta.IgnoreOwnerRemainingTime - deltaTime);
            }

            motion.Velocity = ProjectileSweepKernel.IntegrateVelocity(
                motion.Velocity,
                motion.Gravity,
                motion.Drag,
                motion.MaxSpeed,
                deltaTime
            );

            if (!ProjectileSweepKernel.IsFinite(motion.Velocity))
            {
                motion.Velocity = float3.zero;
                expiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = transform.Position,
                        LastVelocity = float3.zero,
                        Reason = ProjectileExpireReason.Manual,
                    }
                );
                pendingDestroy.Reason = ProjectileExpireReason.Manual;
                pendingDestroy.HasDetonationOrigin = 0;
                pendingDestroy.DetonationOrigin = float3.zero;
                pendingDestroyEnabled.ValueRW = true;
                return;
            }

            var currentPos = transform.Position;
            var remainingDt = deltaTime;
            var hitDistanceLimit = false;

            for (var substep = 0; substep < ProjectileSweepKernel.MaxSubstepsPerStep && remainingDt > 1e-6f; substep++)
            {
                var speedSq = math.lengthsq(motion.Velocity);
                if (!(speedSq > ProjectileSweepKernel.MinDirectionLengthSq))
                {
                    lifetime.ElapsedTime += remainingDt;
                    remainingDt = 0f;
                    break;
                }

                var speed = math.sqrt(speedSq);
                var dir = motion.Velocity / speed;
                var moveDistance = speed * remainingDt;

                if (lifetime.MaxDistance > 0f)
                {
                    var remainingMaxDist = math.max(0f, lifetime.MaxDistance - lifetime.TraveledDistance);
                    if (moveDistance >= remainingMaxDist)
                    {
                        moveDistance = remainingMaxDist;
                        hitDistanceLimit = true;
                    }
                }

                if (!(moveDistance > 1e-6f))
                {
                    lifetime.ElapsedTime += remainingDt;
                    remainingDt = 0f;
                    break;
                }

                var ignoredEntities =
                    hasHitHistory && hitHistory.Length > 0 ? hitHistory.Reinterpret<Entity>().AsNativeArray() : default;
                if (
                    !ProjectileSweepKernel.SweepClosest(
                        in collisionWorld,
                        currentPos,
                        dir,
                        moveDistance,
                        shape.Radius,
                        in collision.Filter,
                        collision.QueryInteraction,
                        ignoreOwner,
                        ignoredEntities,
                        out var sweepHit
                    )
                )
                {
                    currentPos += dir * moveDistance;
                    lifetime.TraveledDistance += moveDistance;
                    var dtStep = hitDistanceLimit ? math.min(remainingDt, moveDistance / speed) : remainingDt;
                    lifetime.ElapsedTime += dtStep;
                    remainingDt = 0f;
                    break;
                }

                var traveledInSubstep = moveDistance * sweepHit.Fraction;
                var hitCenter = currentPos + dir * traveledInSubstep;
                var dtUsed = math.min(remainingDt, traveledInSubstep / speed);
                lifetime.TraveledDistance += traveledInSubstep;
                lifetime.ElapsedTime += dtUsed;
                remainingDt -= dtUsed;

                var incomingVelocity = motion.Velocity;
                var outcome = ProjectileSweepKernel.ResolveHitOutcome(
                    sweepHit.BelongsTo,
                    collision.RemainingPierces,
                    collision.PierceLayerMask,
                    collision.RemainingBounces,
                    collision.BounceLayerMask
                );

                if (outcome == ProjectileHitOutcome.Pierced)
                {
                    collision.RemainingPierces--;
                    if (collision.PierceCount < ushort.MaxValue)
                    {
                        collision.PierceCount++;
                    }

                    if (hasHitHistory)
                    {
                        hitHistory.Add(new ProjectileHitHistory { Entity = sweepHit.Entity });
                        currentPos = hitCenter;
                    }
                    else
                    {
                        currentPos = hitCenter + dir * ProjectileSweepKernel.SkinOffset;
                    }

                    hitWriter.Enqueue(
                        new ProjectileHitEvent
                        {
                            ProjectileEntity = entity,
                            SourceEntity = meta.SourceEntity,
                            PayloadEntity = meta.PayloadEntity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            HitEntity = sweepHit.Entity,
                            ColliderKey = sweepHit.ColliderKey,
                            Position = sweepHit.Position,
                            Normal = sweepHit.Normal,
                            IncomingVelocity = incomingVelocity,
                            Distance = lifetime.TraveledDistance,
                            Outcome = ProjectileHitOutcome.Pierced,
                            BounceIndex = collision.BounceCount,
                            PierceIndex = collision.PierceCount,
                        }
                    );

                    motion.Velocity *= collision.PierceSpeedRetention;
                    hitDistanceLimit = false;
                    continue;
                }

                if (outcome == ProjectileHitOutcome.Bounced)
                {
                    collision.RemainingBounces--;
                    if (collision.BounceCount < ushort.MaxValue)
                    {
                        collision.BounceCount++;
                    }

                    if (hasHitHistory)
                    {
                        hitHistory.Clear();
                    }

                    hitWriter.Enqueue(
                        new ProjectileHitEvent
                        {
                            ProjectileEntity = entity,
                            SourceEntity = meta.SourceEntity,
                            PayloadEntity = meta.PayloadEntity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            HitEntity = sweepHit.Entity,
                            ColliderKey = sweepHit.ColliderKey,
                            Position = sweepHit.Position,
                            Normal = sweepHit.Normal,
                            IncomingVelocity = incomingVelocity,
                            Distance = lifetime.TraveledDistance,
                            Outcome = ProjectileHitOutcome.Bounced,
                            BounceIndex = collision.BounceCount,
                            PierceIndex = collision.PierceCount,
                        }
                    );

                    motion.Velocity = ProjectileSweepKernel.ComputeBounceVelocity(
                        incomingVelocity,
                        sweepHit.Normal,
                        collision.Restitution,
                        collision.BounceDamping
                    );
                    currentPos = hitCenter + sweepHit.Normal * ProjectileSweepKernel.SkinOffset;
                    hitDistanceLimit = false;
                    continue;
                }

                // Impacted
                transform.Position = hitCenter;
                if (motion.OrientToVelocity)
                {
                    transform.Rotation = ProjectileFactory.ComputeRotation(motion.Velocity, transform.Rotation);
                }

                hitWriter.Enqueue(
                    new ProjectileHitEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        HitEntity = sweepHit.Entity,
                        ColliderKey = sweepHit.ColliderKey,
                        Position = sweepHit.Position,
                        Normal = sweepHit.Normal,
                        IncomingVelocity = incomingVelocity,
                        Distance = lifetime.TraveledDistance,
                        Outcome = ProjectileHitOutcome.Impacted,
                        BounceIndex = collision.BounceCount,
                        PierceIndex = collision.PierceCount,
                    }
                );

                expiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = hitCenter,
                        LastVelocity = incomingVelocity,
                        Reason = ProjectileExpireReason.Impacted,
                    }
                );

                pendingDestroy.Reason = ProjectileExpireReason.Impacted;
                pendingDestroy.DetonationOrigin = hitCenter + sweepHit.Normal * ProjectileSweepKernel.SkinOffset;
                pendingDestroy.HasDetonationOrigin = 1;
                pendingDestroyEnabled.ValueRW = true;
                return;
            }

            if (remainingDt > 0f)
            {
                lifetime.ElapsedTime += remainingDt;
            }

            transform.Position = currentPos;
            if (motion.OrientToVelocity)
            {
                transform.Rotation = ProjectileFactory.ComputeRotation(motion.Velocity, transform.Rotation);
            }

            if (hitDistanceLimit)
            {
                expiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = currentPos,
                        LastVelocity = motion.Velocity,
                        Reason = ProjectileExpireReason.DistanceExpired,
                    }
                );
                pendingDestroy.Reason = ProjectileExpireReason.DistanceExpired;
                pendingDestroy.DetonationOrigin = currentPos;
                pendingDestroy.HasDetonationOrigin = 1;
                pendingDestroyEnabled.ValueRW = true;
                return;
            }

            if (lifetime.MaxLifetime > 0f && lifetime.ElapsedTime >= lifetime.MaxLifetime)
            {
                expiredWriter.Enqueue(
                    new ProjectileExpiredEvent
                    {
                        ProjectileEntity = entity,
                        SourceEntity = meta.SourceEntity,
                        PayloadEntity = meta.PayloadEntity,
                        Owner = meta.Owner,
                        Faction = meta.Faction,
                        PayloadId = meta.PayloadId,
                        Position = currentPos,
                        LastVelocity = motion.Velocity,
                        Reason = ProjectileExpireReason.LifetimeExpired,
                    }
                );
                pendingDestroy.Reason = ProjectileExpireReason.LifetimeExpired;
                pendingDestroy.DetonationOrigin = currentPos;
                pendingDestroy.HasDetonationOrigin = 1;
                pendingDestroyEnabled.ValueRW = true;
            }
        }

        [BurstCompile]
        private struct FlushEventsJob : IJob
        {
            public Entity SingletonEntity;
            public NativeQueue<ProjectileHitEvent> HitQueue;
            public NativeQueue<ProjectileExpiredEvent> ExpiredQueue;
            public BufferLookup<ProjectileHitEvent> HitBufferLookup;
            public BufferLookup<ProjectileExpiredEvent> ExpiredBufferLookup;

            public void Execute()
            {
                var hitBuffer = HitBufferLookup[SingletonEntity];
                while (HitQueue.TryDequeue(out var hit))
                {
                    hitBuffer.Add(hit);
                }

                var expiredBuffer = ExpiredBufferLookup[SingletonEntity];
                while (ExpiredQueue.TryDequeue(out var expired))
                {
                    expiredBuffer.Add(expired);
                }
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileStepAndSweepSystem))]
    [UpdateBefore(typeof(ProjectileDetonationAndFlushSystem))]
    [BurstCompile]
    public partial struct ProjectileBeamResolveSystem : ISystem
    {
        private BufferLookup<ProjectileBeamRequest> _requestBufferLookup;
        private BufferLookup<ProjectileHitEvent> _hitBufferLookup;
        private BufferLookup<ProjectileBeamSegment> _segmentBufferLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _requestBufferLookup = state.GetBufferLookup<ProjectileBeamRequest>(false);
            _hitBufferLookup = state.GetBufferLookup<ProjectileHitEvent>(false);
            _segmentBufferLookup = state.GetBufferLookup<ProjectileBeamSegment>(false);
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();
            _requestBufferLookup.Update(ref state);
            _hitBufferLookup.Update(ref state);
            _segmentBufferLookup.Update(ref state);

            var job = new ResolveBeamsJob
            {
                SingletonEntity = singletonEntity,
                CollisionWorld = physicsWorld.CollisionWorld,
                RequestBufferLookup = _requestBufferLookup,
                HitBufferLookup = _hitBufferLookup,
                SegmentBufferLookup = _segmentBufferLookup,
            };
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        private struct ResolveBeamsJob : IJob
        {
            public Entity SingletonEntity;

            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public BufferLookup<ProjectileBeamRequest> RequestBufferLookup;
            public BufferLookup<ProjectileHitEvent> HitBufferLookup;
            public BufferLookup<ProjectileBeamSegment> SegmentBufferLookup;

            public void Execute()
            {
                var requests = RequestBufferLookup[SingletonEntity];
                if (requests.Length == 0)
                {
                    return;
                }

                var hitBuffer = HitBufferLookup[SingletonEntity];
                var segmentBuffer = SegmentBufferLookup[SingletonEntity];
                var ignored = new NativeList<Entity>(8, Allocator.Temp);

                for (var r = 0; r < requests.Length; r++)
                {
                    var req = requests[r];
                    if (
                        !ProjectileSweepKernel.IsFinite(req.Origin)
                        || !ProjectileSweepKernel.IsFinite(req.Direction)
                        || !ProjectileSweepKernel.IsFinite(req.MaxDistance)
                        || !ProjectileSweepKernel.IsFinite(req.Radius)
                    )
                    {
                        continue;
                    }

                    var dirLenSq = math.lengthsq(req.Direction);
                    if (!(dirLenSq > ProjectileSweepKernel.MinDirectionLengthSq) || !(req.MaxDistance > 1e-6f))
                    {
                        continue;
                    }

                    var filter = ProjectileDesc.IsEmptyFilter(in req.CollisionFilter)
                        ? CollisionFilter.Default
                        : req.CollisionFilter;

                    var currentPos = req.Origin;
                    var dir = req.Direction * math.rsqrt(dirLenSq);
                    var remainingDist = req.MaxDistance;
                    var traveledDist = 0f;
                    var remainingBounces = math.max(0, req.MaxBounces);
                    var remainingPierces = math.max(0, req.MaxPierces);
                    ushort bounceCount = 0;
                    ushort pierceCount = 0;
                    var segmentIndex = 0;
                    var maxIterations = math.clamp(
                        math.min(remainingBounces, 64) + math.min(remainingPierces, 64) + 1,
                        1,
                        64
                    );

                    ignored.Clear();

                    for (var iter = 0; iter < maxIterations && remainingDist > 1e-5f; iter++)
                    {
                        if (
                            !ProjectileSweepKernel.SweepClosest(
                                in CollisionWorld,
                                currentPos,
                                dir,
                                remainingDist,
                                math.max(0f, req.Radius),
                                in filter,
                                req.QueryInteraction,
                                req.Owner,
                                ignored.AsArray(),
                                out var sweepHit
                            )
                        )
                        {
                            var endPos = currentPos + dir * remainingDist;
                            segmentBuffer.Add(
                                new ProjectileBeamSegment
                                {
                                    RequestId = req.RequestId,
                                    SegmentIndex = segmentIndex++,
                                    Start = currentPos,
                                    End = endPos,
                                    DidHit = 0,
                                    HitNormal = float3.zero,
                                }
                            );
                            break;
                        }

                        var segDist = remainingDist * sweepHit.Fraction;
                        var hitCenter = currentPos + dir * segDist;
                        traveledDist += segDist;
                        remainingDist -= segDist;

                        var outcome = ProjectileSweepKernel.ResolveHitOutcome(
                            sweepHit.BelongsTo,
                            remainingPierces,
                            req.PierceLayerMask,
                            remainingBounces,
                            req.BounceLayerMask
                        );

                        segmentBuffer.Add(
                            new ProjectileBeamSegment
                            {
                                RequestId = req.RequestId,
                                SegmentIndex = segmentIndex++,
                                Start = currentPos,
                                End = hitCenter,
                                DidHit = 1,
                                HitNormal = sweepHit.Normal,
                            }
                        );

                        if (outcome == ProjectileHitOutcome.Pierced)
                        {
                            remainingPierces--;
                            if (pierceCount < ushort.MaxValue)
                            {
                                pierceCount++;
                            }

                            ignored.Add(sweepHit.Entity);

                            hitBuffer.Add(
                                new ProjectileHitEvent
                                {
                                    ProjectileEntity = Entity.Null,
                                    SourceEntity = req.SourceEntity,
                                    PayloadEntity = req.PayloadEntity,
                                    Owner = req.Owner,
                                    Faction = req.Faction,
                                    PayloadId = req.PayloadId,
                                    HitEntity = sweepHit.Entity,
                                    ColliderKey = sweepHit.ColliderKey,
                                    Position = sweepHit.Position,
                                    Normal = sweepHit.Normal,
                                    IncomingVelocity = dir,
                                    Distance = traveledDist,
                                    Outcome = ProjectileHitOutcome.Pierced,
                                    BounceIndex = bounceCount,
                                    PierceIndex = pierceCount,
                                }
                            );

                            currentPos = hitCenter;
                            continue;
                        }

                        if (outcome == ProjectileHitOutcome.Bounced)
                        {
                            remainingBounces--;
                            if (bounceCount < ushort.MaxValue)
                            {
                                bounceCount++;
                            }

                            ignored.Clear();

                            hitBuffer.Add(
                                new ProjectileHitEvent
                                {
                                    ProjectileEntity = Entity.Null,
                                    SourceEntity = req.SourceEntity,
                                    PayloadEntity = req.PayloadEntity,
                                    Owner = req.Owner,
                                    Faction = req.Faction,
                                    PayloadId = req.PayloadId,
                                    HitEntity = sweepHit.Entity,
                                    ColliderKey = sweepHit.ColliderKey,
                                    Position = sweepHit.Position,
                                    Normal = sweepHit.Normal,
                                    IncomingVelocity = dir,
                                    Distance = traveledDist,
                                    Outcome = ProjectileHitOutcome.Bounced,
                                    BounceIndex = bounceCount,
                                    PierceIndex = pierceCount,
                                }
                            );

                            dir = math.normalizesafe(math.reflect(dir, sweepHit.Normal), -dir);
                            currentPos = hitCenter + sweepHit.Normal * ProjectileSweepKernel.SkinOffset;
                            continue;
                        }

                        hitBuffer.Add(
                            new ProjectileHitEvent
                            {
                                ProjectileEntity = Entity.Null,
                                SourceEntity = req.SourceEntity,
                                PayloadEntity = req.PayloadEntity,
                                Owner = req.Owner,
                                Faction = req.Faction,
                                PayloadId = req.PayloadId,
                                HitEntity = sweepHit.Entity,
                                ColliderKey = sweepHit.ColliderKey,
                                Position = sweepHit.Position,
                                Normal = sweepHit.Normal,
                                IncomingVelocity = dir,
                                Distance = traveledDist,
                                Outcome = ProjectileHitOutcome.Impacted,
                                BounceIndex = bounceCount,
                                PierceIndex = pierceCount,
                            }
                        );
                        break;
                    }
                }

                ignored.Dispose();
                requests.Clear();
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileBeamResolveSystem))]
    [UpdateBefore(typeof(ProjectileEventConsumptionSystemGroup))]
    [BurstCompile]
    public partial struct ProjectileDetonationAndFlushSystem : ISystem
    {
        private BufferLookup<ProjectileHitEvent> _hitBufferLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _hitBufferLookup = state.GetBufferLookup<ProjectileHitEvent>(false);
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
            state.RequireForUpdate<ProjectileDetonation>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();
            var hitQueue = new NativeQueue<ProjectileHitEvent>(Allocator.TempJob);

            var job = new DetonationJob
            {
                CollisionWorld = physicsWorld.CollisionWorld,
                HitWriter = hitQueue.AsParallelWriter(),
            };
            var handle = job.ScheduleParallel(state.Dependency);

            _hitBufferLookup.Update(ref state);
            var flushJob = new FlushDetonationHitsJob
            {
                SingletonEntity = singletonEntity,
                HitQueue = hitQueue,
                HitBufferLookup = _hitBufferLookup,
            };
            handle = flushJob.Schedule(handle);
            handle = hitQueue.Dispose(handle);
            state.Dependency = handle;
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag), typeof(ProjectilePendingDestroy))]
        private partial struct DetonationJob : IJobEntity
        {
            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public NativeQueue<ProjectileHitEvent>.ParallelWriter HitWriter;

            public void Execute(
                Entity entity,
                in LocalTransform transform,
                in ProjectileMotion motion,
                in ProjectileMeta meta,
                in ProjectileCollision collision,
                in ProjectileDetonation detonation,
                in ProjectilePendingDestroy pending
            )
            {
                if (!ProjectileSweepKernel.ShouldDetonate(detonation.Trigger, pending.Reason))
                {
                    return;
                }

                if (!ProjectileSweepKernel.IsFinite(detonation.Radius) || !(detonation.Radius > 1e-5f))
                {
                    return;
                }

                var center = pending.HasDetonationOrigin != 0 ? pending.DetonationOrigin : transform.Position;
                if (!ProjectileSweepKernel.IsFinite(center))
                {
                    return;
                }

                var overlapHits = new NativeList<DistanceHit>(16, Allocator.Temp);
                ProjectileSweepKernel.OverlapSphereUnique(
                    in CollisionWorld,
                    center,
                    detonation.Radius,
                    in detonation.Filter,
                    ref overlapHits
                );

                for (var i = 0; i < overlapHits.Length; i++)
                {
                    var hit = overlapHits[i];
                    if (
                        detonation.RequireLineOfSight != 0
                        && !ProjectileSweepKernel.HasLineOfSight(
                            in CollisionWorld,
                            center,
                            hit.Position,
                            hit.Entity,
                            in detonation.LineOfSightFilter
                        )
                    )
                    {
                        continue;
                    }

                    HitWriter.Enqueue(
                        new ProjectileHitEvent
                        {
                            ProjectileEntity = entity,
                            SourceEntity = meta.SourceEntity,
                            PayloadEntity = meta.PayloadEntity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            HitEntity = hit.Entity,
                            ColliderKey = hit.ColliderKey,
                            Position = hit.Position,
                            Normal = math.normalizesafe(hit.SurfaceNormal, math.up()),
                            IncomingVelocity = motion.Velocity,
                            Distance = math.max(0f, hit.Distance),
                            Outcome = ProjectileHitOutcome.AreaEffect,
                            BounceIndex = collision.BounceCount,
                            PierceIndex = collision.PierceCount,
                        }
                    );
                }

                overlapHits.Dispose();
            }
        }

        [BurstCompile]
        private struct FlushDetonationHitsJob : IJob
        {
            public Entity SingletonEntity;
            public NativeQueue<ProjectileHitEvent> HitQueue;
            public BufferLookup<ProjectileHitEvent> HitBufferLookup;

            public void Execute()
            {
                var hitBuffer = HitBufferLookup[SingletonEntity];
                while (HitQueue.TryDequeue(out var hit))
                {
                    hitBuffer.Add(hit);
                }
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileEventConsumptionSystemGroup))]
    [BurstCompile]
    public partial struct ProjectileCleanupSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
            state.RequireForUpdate<ProjectileTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var ecbSingleton = SystemAPI.GetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
            var ecb = ecbSingleton.CreateCommandBuffer(state.WorldUnmanaged).AsParallelWriter();
            var cleanupJob = new CleanupProjectilesJob { Ecb = ecb };
            state.Dependency = cleanupJob.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag), typeof(ProjectilePendingDestroy))]
        private partial struct CleanupProjectilesJob : IJobEntity
        {
            public EntityCommandBuffer.ParallelWriter Ecb;

            public void Execute([ChunkIndexInQuery] int chunkIndex, Entity entity)
            {
                Ecb.DestroyEntity(chunkIndex, entity);
            }
        }
    }
}
