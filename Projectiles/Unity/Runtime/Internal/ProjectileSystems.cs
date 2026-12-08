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
        public void OnCreate(ref SystemState state)
        {
            ProjectileFactory.EnsureSingleton(state.EntityManager);
            state.RequireForUpdate<ProjectileEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            state.EntityManager.GetBuffer<ProjectileHitEvent>(singletonEntity).Clear();
            state.EntityManager.GetBuffer<ProjectileExpiredEvent>(singletonEntity).Clear();
            state.EntityManager.GetBuffer<ProjectileBeamSegment>(singletonEntity).Clear();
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
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var timeScale = SystemAPI.GetComponent<ProjectileTimeScale>(singletonEntity);
            var dt = timeScale.IsPaused ? 0f : SystemAPI.Time.DeltaTime * math.max(0f, timeScale.Scale);
            if (dt <= 0f)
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

                if (shape.SyncTransformScale != 0 && shape.Radius > ProjectileSweepKernel.RaycastRadiusThreshold)
                {
                    transform.Scale = shape.Radius * 2f;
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
                if (lifetime.ElapsedTime < homing.ActivationDelay)
                {
                    return;
                }

                if (homing.TargetEntity != Entity.Null)
                {
                    if (TransformLookup.TryGetComponent(homing.TargetEntity, out var targetTransform))
                    {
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
                if (toTargetLenSq <= 1e-6f)
                {
                    if (homing.TargetEntity == Entity.Null)
                    {
                        homingEnabled.ValueRW = false;
                    }

                    return;
                }

                var speedSq = math.lengthsq(motion.Velocity);
                if (speedSq <= ProjectileSweepKernel.MinDirectionLengthSq)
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
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var timeScale = SystemAPI.GetComponent<ProjectileTimeScale>(singletonEntity);
            var dt = timeScale.IsPaused ? 0f : SystemAPI.Time.DeltaTime * math.max(0f, timeScale.Scale);

            var hitQueue = new NativeQueue<ProjectileHitEvent>(Allocator.TempJob);
            var expiredQueue = new NativeQueue<ProjectileExpiredEvent>(Allocator.TempJob);

            var manualExpiredJob = new EmitManualExpiredJob { ExpiredWriter = expiredQueue.AsParallelWriter() };
            state.Dependency = manualExpiredJob.ScheduleParallel(state.Dependency);

            if (dt > 0f)
            {
                var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();
                var stepJob = new StepAndSweepJob
                {
                    DeltaTime = dt,
                    CollisionWorld = physicsWorld.CollisionWorld,
                    HitWriter = hitQueue.AsParallelWriter(),
                    ExpiredWriter = expiredQueue.AsParallelWriter(),
                };
                state.Dependency = stepJob.ScheduleParallel(state.Dependency);
            }

            var flushJob = new FlushEventsJob
            {
                HitQueue = hitQueue,
                ExpiredQueue = expiredQueue,
                HitBuffer = SystemAPI.GetBuffer<ProjectileHitEvent>(singletonEntity),
                ExpiredBuffer = SystemAPI.GetBuffer<ProjectileExpiredEvent>(singletonEntity),
            };
            state.Dependency = flushJob.Schedule(state.Dependency);
            state.Dependency = hitQueue.Dispose(state.Dependency);
            state.Dependency = expiredQueue.Dispose(state.Dependency);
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
        private unsafe partial struct StepAndSweepJob : IJobEntity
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
                var ignoreOwner = meta.IgnoreOwnerRemainingTime > 0f ? meta.Owner : Entity.Null;
                if (meta.IgnoreOwnerRemainingTime > 0f)
                {
                    meta.IgnoreOwnerRemainingTime = math.max(0f, meta.IgnoreOwnerRemainingTime - DeltaTime);
                }

                motion.Velocity = ProjectileSweepKernel.IntegrateVelocity(
                    motion.Velocity,
                    motion.Gravity,
                    motion.Drag,
                    motion.MaxSpeed,
                    DeltaTime
                );

                var currentPos = transform.Position;
                var remainingDt = DeltaTime;
                var hitDistanceLimit = false;

                for (
                    var substep = 0;
                    substep < ProjectileSweepKernel.MaxSubstepsPerStep && remainingDt > 1e-6f;
                    substep++
                )
                {
                    var speedSq = math.lengthsq(motion.Velocity);
                    if (speedSq <= ProjectileSweepKernel.MinDirectionLengthSq)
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

                    if (moveDistance <= 1e-6f)
                    {
                        lifetime.ElapsedTime += remainingDt;
                        remainingDt = 0f;
                        break;
                    }

                    var ignoredPtr = hitHistory.Length > 0 ? (Entity*)hitHistory.GetUnsafeReadOnlyPtr() : null;
                    if (
                        !ProjectileSweepKernel.SweepClosest(
                            in CollisionWorld,
                            currentPos,
                            dir,
                            moveDistance,
                            shape.Radius,
                            in collision.Filter,
                            collision.QueryInteraction,
                            ignoreOwner,
                            ignoredPtr,
                            hitHistory.Length,
                            out var sweepHit
                        )
                    )
                    {
                        currentPos += dir * moveDistance;
                        lifetime.TraveledDistance += moveDistance;
                        lifetime.ElapsedTime += remainingDt;
                        remainingDt = 0f;
                        break;
                    }

                    var traveledInSubstep = moveDistance * sweepHit.Fraction;
                    var hitCenter = currentPos + dir * traveledInSubstep;
                    var dtUsed = remainingDt * sweepHit.Fraction;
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
                        collision.PierceCount++;
                        hitHistory.Add(new ProjectileHitHistory { Entity = sweepHit.Entity });

                        HitWriter.Enqueue(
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
                        currentPos = hitCenter + dir * ProjectileSweepKernel.SkinOffset;
                        hitDistanceLimit = false;
                        continue;
                    }

                    if (outcome == ProjectileHitOutcome.Bounced)
                    {
                        collision.RemainingBounces--;
                        collision.BounceCount++;
                        hitHistory.Clear();

                        HitWriter.Enqueue(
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

                    HitWriter.Enqueue(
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

                    ExpiredWriter.Enqueue(
                        new ProjectileExpiredEvent
                        {
                            ProjectileEntity = entity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            Position = hitCenter,
                            LastVelocity = incomingVelocity,
                            Reason = ProjectileExpireReason.Impacted,
                        }
                    );

                    pendingDestroy.Reason = ProjectileExpireReason.Impacted;
                    pendingDestroyEnabled.ValueRW = true;
                    return;
                }

                transform.Position = currentPos;
                if (motion.OrientToVelocity)
                {
                    transform.Rotation = ProjectileFactory.ComputeRotation(motion.Velocity, transform.Rotation);
                }

                if (hitDistanceLimit)
                {
                    ExpiredWriter.Enqueue(
                        new ProjectileExpiredEvent
                        {
                            ProjectileEntity = entity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            Position = currentPos,
                            LastVelocity = motion.Velocity,
                            Reason = ProjectileExpireReason.DistanceExpired,
                        }
                    );
                    pendingDestroy.Reason = ProjectileExpireReason.DistanceExpired;
                    pendingDestroyEnabled.ValueRW = true;
                    return;
                }

                if (lifetime.MaxLifetime > 0f && lifetime.ElapsedTime >= lifetime.MaxLifetime)
                {
                    ExpiredWriter.Enqueue(
                        new ProjectileExpiredEvent
                        {
                            ProjectileEntity = entity,
                            Owner = meta.Owner,
                            Faction = meta.Faction,
                            PayloadId = meta.PayloadId,
                            Position = currentPos,
                            LastVelocity = motion.Velocity,
                            Reason = ProjectileExpireReason.LifetimeExpired,
                        }
                    );
                    pendingDestroy.Reason = ProjectileExpireReason.LifetimeExpired;
                    pendingDestroyEnabled.ValueRW = true;
                }
            }
        }

        [BurstCompile]
        private struct FlushEventsJob : IJob
        {
            public NativeQueue<ProjectileHitEvent> HitQueue;
            public NativeQueue<ProjectileExpiredEvent> ExpiredQueue;
            public DynamicBuffer<ProjectileHitEvent> HitBuffer;
            public DynamicBuffer<ProjectileExpiredEvent> ExpiredBuffer;

            public void Execute()
            {
                while (HitQueue.TryDequeue(out var hit))
                {
                    HitBuffer.Add(hit);
                }

                while (ExpiredQueue.TryDequeue(out var expired))
                {
                    ExpiredBuffer.Add(expired);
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
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var requests = SystemAPI.GetBuffer<ProjectileBeamRequest>(singletonEntity);
            if (requests.Length == 0)
            {
                return;
            }

            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();
            var job = new ResolveBeamsJob
            {
                CollisionWorld = physicsWorld.CollisionWorld,
                Requests = requests,
                HitBuffer = SystemAPI.GetBuffer<ProjectileHitEvent>(singletonEntity),
                SegmentBuffer = SystemAPI.GetBuffer<ProjectileBeamSegment>(singletonEntity),
            };
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        private unsafe struct ResolveBeamsJob : IJob
        {
            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public DynamicBuffer<ProjectileBeamRequest> Requests;
            public DynamicBuffer<ProjectileHitEvent> HitBuffer;
            public DynamicBuffer<ProjectileBeamSegment> SegmentBuffer;

            public void Execute()
            {
                var ignored = new NativeList<Entity>(8, Allocator.Temp);

                for (var r = 0; r < Requests.Length; r++)
                {
                    var req = Requests[r];
                    var dirLenSq = math.lengthsq(req.Direction);
                    if (dirLenSq <= ProjectileSweepKernel.MinDirectionLengthSq || req.MaxDistance <= 1e-6f)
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
                    var maxIterations = math.clamp(remainingBounces + remainingPierces + 1, 1, 64);

                    ignored.Clear();

                    for (var iter = 0; iter < maxIterations && remainingDist > 1e-5f; iter++)
                    {
                        var ignoredPtr = ignored.Length > 0 ? (Entity*)ignored.GetUnsafeReadOnlyPtr() : null;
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
                                ignoredPtr,
                                ignored.Length,
                                out var sweepHit
                            )
                        )
                        {
                            var endPos = currentPos + dir * remainingDist;
                            SegmentBuffer.Add(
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

                        SegmentBuffer.Add(
                            new ProjectileBeamSegment
                            {
                                RequestId = req.RequestId,
                                SegmentIndex = segmentIndex++,
                                Start = currentPos,
                                End = sweepHit.Position,
                                DidHit = 1,
                                HitNormal = sweepHit.Normal,
                            }
                        );

                        if (outcome == ProjectileHitOutcome.Pierced)
                        {
                            remainingPierces--;
                            pierceCount++;
                            ignored.Add(sweepHit.Entity);

                            HitBuffer.Add(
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

                            currentPos = hitCenter + dir * ProjectileSweepKernel.SkinOffset;
                            continue;
                        }

                        if (outcome == ProjectileHitOutcome.Bounced)
                        {
                            remainingBounces--;
                            bounceCount++;
                            ignored.Clear();

                            HitBuffer.Add(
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

                        HitBuffer.Add(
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
                Requests.Clear();
            }
        }
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileBeamResolveSystem))]
    [UpdateBefore(typeof(ProjectileEventConsumptionSystemGroup))]
    [BurstCompile]
    public partial struct ProjectileDetonationAndFlushSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singletonEntity = SystemAPI.GetSingletonEntity<ProjectileEventSingleton>();
            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();

            var job = new DetonationJob
            {
                CollisionWorld = physicsWorld.CollisionWorld,
                HitBuffer = SystemAPI.GetBuffer<ProjectileHitEvent>(singletonEntity),
            };
            state.Dependency = job.Schedule(state.Dependency);
        }

        [BurstCompile]
        [WithAll(typeof(ProjectileTag))]
        [WithPresent(typeof(ProjectilePendingDestroy))]
        private partial struct DetonationJob : IJobEntity
        {
            [ReadOnly]
            public CollisionWorld CollisionWorld;

            public DynamicBuffer<ProjectileHitEvent> HitBuffer;

            public void Execute(
                Entity entity,
                in LocalTransform transform,
                in ProjectileMotion motion,
                in ProjectileMeta meta,
                in ProjectileCollision collision,
                in ProjectileDetonation detonation,
                in ProjectilePendingDestroy pending,
                EnabledRefRO<ProjectilePendingDestroy> pendingEnabled
            )
            {
                if (!pendingEnabled.ValueRO)
                {
                    return;
                }

                if (!ProjectileSweepKernel.ShouldDetonate(detonation.Trigger, pending.Reason))
                {
                    return;
                }

                if (detonation.Radius <= 1e-5f)
                {
                    return;
                }

                var center = transform.Position;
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

                    HitBuffer.Add(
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
    }

    [UpdateInGroup(typeof(ProjectileSystemGroup))]
    [UpdateAfter(typeof(ProjectileEventConsumptionSystemGroup))]
    [BurstCompile]
    public partial struct ProjectileCleanupSystem : ISystem
    {
        private EntityQuery _cleanupQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _cleanupQuery = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<ProjectileTag, ProjectilePendingDestroy>()
                .Build(ref state);
            state.RequireForUpdate<ProjectileEventSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency.Complete();
            if (!_cleanupQuery.IsEmpty)
            {
                state.EntityManager.DestroyEntity(_cleanupQuery);
            }
        }
    }
}
