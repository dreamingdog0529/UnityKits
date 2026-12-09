using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.CharacterController;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;

namespace UnityKits.Movement
{
    [UpdateInGroup(typeof(PhysicsSystemGroup))]
    [UpdateAfter(typeof(PhysicsInitializeGroup))]
    [UpdateBefore(typeof(PhysicsSimulationGroup))]
    public partial class MovementSystemGroup : ComponentSystemGroup { }

    [UpdateInGroup(typeof(MovementSystemGroup))]
    [BurstCompile]
    public partial struct MovementPrepareAndCrouchSystem : ISystem
    {
        private BufferLookup<MotorIgnoredEntity> _ignoredLookup;
        private ComponentLookup<MotorJumpState> _jumpLookup;
        private ComponentLookup<MotorExternalForce> _forceLookup;
        private BufferLookup<StatefulKinematicCharacterHit> _statefulHitsLookup;
        private ComponentLookup<MotorEventFlags> _eventLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _ignoredLookup = state.GetBufferLookup<MotorIgnoredEntity>(true);
            _jumpLookup = state.GetComponentLookup<MotorJumpState>(false);
            _forceLookup = state.GetComponentLookup<MotorExternalForce>(false);
            _statefulHitsLookup = state.GetBufferLookup<StatefulKinematicCharacterHit>(false);
            _eventLookup = state.GetComponentLookup<MotorEventFlags>(false);
            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _ignoredLookup.Update(ref state);
            _jumpLookup.Update(ref state);
            _forceLookup.Update(ref state);
            _statefulHitsLookup.Update(ref state);
            _eventLookup.Update(ref state);
            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();

            var pendingJob = new ConsumePendingMotionJob
            {
                JumpLookup = _jumpLookup,
                ForceLookup = _forceLookup,
                StatefulHitsLookup = _statefulHitsLookup,
            };
            pendingJob.ScheduleParallel();

            var crouchJob = new UpdateCrouchJob
            {
                CollisionWorld = physicsWorld.CollisionWorld,
                IgnoredLookup = _ignoredLookup,
                EventLookup = _eventLookup,
            };
            crouchJob.ScheduleParallel();
        }

        [BurstCompile]
        [WithAll(typeof(Simulate))]
        private partial struct ConsumePendingMotionJob : IJobEntity
        {
            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorJumpState> JumpLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorExternalForce> ForceLookup;

            [NativeDisableParallelForRestriction]
            public BufferLookup<StatefulKinematicCharacterHit> StatefulHitsLookup;

            public void Execute(
                Entity entity,
                ref LocalTransform transform,
                ref MotorGameplayState state,
                ref KinematicCharacterBody body,
                ref MotorPendingMotion pending,
                EnabledRefRW<MotorPendingMotion> pendingEnabled
            )
            {
                if (state.ManualStepOnly)
                {
                    return;
                }

                state.PoseWarpedThisStep = false;
                if (pending.HasYaw)
                {
                    state.Yaw = pending.QueuedYaw;
                    transform.Rotation = quaternion.RotateY(math.radians(state.Yaw));
                }

                if (pending.HasPosition)
                {
                    transform.Position = pending.QueuedPosition;
                    state.PoseWarpedThisStep = true;
                    body.ParentEntity = Entity.Null;
                    body.ParentVelocity = float3.zero;
                    state.PlatformVelocity = float3.zero;
                    if (pending.IsTeleport)
                    {
                        state.KinematicVelocity = float3.zero;
                        state.DynamicVelocity = float3.zero;
                        body.RelativeVelocity = float3.zero;

                        if (JumpLookup.HasComponent(entity))
                        {
                            var jump = JumpLookup[entity];
                            jump.CancelPending();
                            JumpLookup[entity] = jump;
                        }

                        if (ForceLookup.HasComponent(entity))
                        {
                            ForceLookup[entity] = default;
                            ForceLookup.SetComponentEnabled(entity, false);
                        }

                        if (StatefulHitsLookup.HasBuffer(entity))
                        {
                            StatefulHitsLookup[entity].Clear();
                        }

                        pending.Flags = 0;
                        pendingEnabled.ValueRW = false;
                        return;
                    }
                }

                pending.Flags &= MotorPendingMotion.FlagHasVelocityOverride;
                if (!pending.HasVelocityOverride)
                {
                    pendingEnabled.ValueRW = false;
                }
            }
        }

        [BurstCompile]
        [WithAll(typeof(Simulate))]
        private unsafe partial struct UpdateCrouchJob : IJobEntity
        {
            [ReadOnly]
            public CollisionWorld CollisionWorld;

            [ReadOnly]
            public BufferLookup<MotorIgnoredEntity> IgnoredLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorEventFlags> EventLookup;

            public void Execute(
                Entity entity,
                ref LocalTransform transform,
                ref PhysicsCollider physicsCollider,
                ref MotorGameplayState state,
                ref MotorCrouchState crouchState,
                in MotorShapeMeta shape,
                in MotorColliderSet colliderSet,
                in MotorInput input,
                in MotorConfig config
            )
            {
                if (state.ManualStepOnly)
                {
                    return;
                }

                ref var settings = ref config.Settings.Value;
                var wantsCrouch =
                    settings.Crouch.Enabled != 0
                    && shape.CanCrouch
                    && (crouchState.Desired != 0 || input.CrouchDesired);
                var currentlyCrouching = state.IsCrouching;
                crouchState.IsCrouching = (byte)(currentlyCrouching ? 1 : 0);

                if (wantsCrouch == currentlyCrouching)
                {
                    return;
                }

                if (wantsCrouch)
                {
                    if (!colliderSet.CrouchingCollider.IsCreated)
                    {
                        return;
                    }

                    var deltaY = (shape.StandingHeight - shape.CrouchHeight) * 0.5f;
                    transform.Position.y -= deltaY;
                    physicsCollider.Value = colliderSet.CrouchingCollider;
                    crouchState.IsCrouching = 1;
                    state.IsCrouching = true;
                    state.CurrentHeight = shape.CrouchHeight;
                    EmitCrouchChanged(entity);
                }
                else
                {
                    if (!colliderSet.StandingCollider.IsCreated)
                    {
                        return;
                    }

                    var deltaY = (shape.StandingHeight - shape.CrouchHeight) * 0.5f;
                    var standingPos = transform.Position + new float3(0f, deltaY, 0f);
                    if (HasStandObstruction(entity, standingPos, transform.Rotation, colliderSet.StandingCollider))
                    {
                        return;
                    }

                    transform.Position = standingPos;
                    physicsCollider.Value = colliderSet.StandingCollider;
                    crouchState.IsCrouching = 0;
                    state.IsCrouching = false;
                    state.CurrentHeight = shape.StandingHeight;
                    EmitCrouchChanged(entity);
                }
            }

            private void EmitCrouchChanged(Entity entity)
            {
                if (!EventLookup.HasComponent(entity))
                {
                    return;
                }

                var evt = EventLookup[entity];
                evt.ChangedMask |= MotorEventFlags.MaskCrouchChanged;
                EventLookup[entity] = evt;
                EventLookup.SetComponentEnabled(entity, true);
            }

            private bool HasStandObstruction(
                Entity self,
                float3 position,
                quaternion rotation,
                BlobAssetReference<Collider> standingCollider
            )
            {
                var input = new ColliderDistanceInput
                {
                    Collider = (Collider*)standingCollider.GetUnsafePtr(),
                    Transform = new RigidTransform(rotation, position),
                    MaxDistance = 0f,
                };
                var collector = new ObstructionCollector(self, IgnoredLookup);
                CollisionWorld.CalculateDistance(input, ref collector);
                return collector.HasObstruction;
            }

            private struct ObstructionCollector : ICollector<DistanceHit>
            {
                private readonly Entity _self;
                private readonly BufferLookup<MotorIgnoredEntity> _ignored;
                public bool EarlyOutOnFirstHit => true;
                public float MaxFraction { get; private set; }
                public int NumHits { get; private set; }
                public bool HasObstruction => NumHits > 0;

                public ObstructionCollector(Entity self, BufferLookup<MotorIgnoredEntity> ignored)
                {
                    _self = self;
                    _ignored = ignored;
                    MaxFraction = 0f;
                    NumHits = 0;
                }

                public bool AddHit(DistanceHit hit)
                {
                    if (hit.Entity == _self || hit.Distance >= -0.02f || !PhysicsUtilities.IsCollidable(hit.Material))
                    {
                        return false;
                    }

                    if (
                        IsEntityIgnored(in _ignored, _self, hit.Entity)
                        || IsEntityIgnored(in _ignored, hit.Entity, _self)
                    )
                    {
                        return false;
                    }

                    NumHits = 1;
                    return true;
                }

                private static bool IsEntityIgnored(
                    in BufferLookup<MotorIgnoredEntity> lookup,
                    Entity source,
                    Entity target
                )
                {
                    if (source == Entity.Null || target == Entity.Null || !lookup.HasBuffer(source))
                    {
                        return false;
                    }

                    var buf = lookup[source];
                    for (var i = 0; i < buf.Length; i++)
                    {
                        if (buf[i].Target == target)
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }
        }
    }

    [UpdateInGroup(typeof(MovementSystemGroup))]
    [UpdateAfter(typeof(MovementPrepareAndCrouchSystem))]
    [BurstCompile]
    public partial struct MovementCharacterPhysicsUpdateSystem : ISystem
    {
        private UnityKitsCharacterUpdateContext _context;
        private KinematicCharacterUpdateContext _baseContext;
        private ComponentLookup<MotorJumpState> _jumpLookup;
        private ComponentLookup<MotorExternalForce> _forceLookup;
        private ComponentLookup<MotorRootMotion> _rootMotionLookup;
        private ComponentLookup<MotorPendingMotion> _pendingLookup;
        private ComponentLookup<MotorEventFlags> _eventLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _context = new UnityKitsCharacterUpdateContext();
            _context.OnSystemCreate(ref state);
            _baseContext = new KinematicCharacterUpdateContext();
            _baseContext.OnSystemCreate(ref state);

            _jumpLookup = state.GetComponentLookup<MotorJumpState>(false);
            _forceLookup = state.GetComponentLookup<MotorExternalForce>(false);
            _rootMotionLookup = state.GetComponentLookup<MotorRootMotion>(false);
            _pendingLookup = state.GetComponentLookup<MotorPendingMotion>(false);
            _eventLookup = state.GetComponentLookup<MotorEventFlags>(false);

            state.RequireForUpdate<PhysicsWorldSingleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _context.OnSystemUpdate(ref state);
            _baseContext.OnSystemUpdate(ref state, SystemAPI.Time, SystemAPI.GetSingleton<PhysicsWorldSingleton>());

            _jumpLookup.Update(ref state);
            _forceLookup.Update(ref state);
            _rootMotionLookup.Update(ref state);
            _pendingLookup.Update(ref state);
            _eventLookup.Update(ref state);

            var job = new MovementCharacterUpdateJob
            {
                Context = _context,
                BaseContext = _baseContext,
                JumpLookup = _jumpLookup,
                ForceLookup = _forceLookup,
                RootMotionLookup = _rootMotionLookup,
                PendingLookup = _pendingLookup,
                EventLookup = _eventLookup,
            };
            job.ScheduleParallel();
        }

        [BurstCompile]
        [WithAll(typeof(Simulate))]
        private partial struct MovementCharacterUpdateJob : IJobEntity, IJobEntityChunkBeginEnd
        {
            public UnityKitsCharacterUpdateContext Context;
            public KinematicCharacterUpdateContext BaseContext;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorJumpState> JumpLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorExternalForce> ForceLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorRootMotion> RootMotionLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorPendingMotion> PendingLookup;

            [NativeDisableParallelForRestriction]
            public ComponentLookup<MotorEventFlags> EventLookup;

            public void Execute(
                Entity entity,
                RefRW<LocalTransform> localTransform,
                RefRW<KinematicCharacterProperties> characterProperties,
                RefRW<KinematicCharacterBody> characterBody,
                RefRW<PhysicsCollider> physicsCollider,
                RefRW<MotorGameplayState> gameplayState,
                RefRW<MotorInput> motorInput,
                in MotorConfig config,
                in MotorShapeMeta shape,
                DynamicBuffer<KinematicCharacterHit> characterHitsBuffer,
                DynamicBuffer<StatefulKinematicCharacterHit> statefulHitsBuffer,
                DynamicBuffer<KinematicCharacterDeferredImpulse> deferredImpulsesBuffer,
                DynamicBuffer<KinematicVelocityProjectionHit> velocityProjectionHits
            )
            {
                if (gameplayState.ValueRO.ManualStepOnly)
                {
                    return;
                }

                var processor = new UnityKitsCharacterProcessor
                {
                    CharacterDataAccess = new KinematicCharacterDataAccess(
                        entity,
                        localTransform,
                        characterProperties,
                        characterBody,
                        physicsCollider,
                        characterHitsBuffer,
                        statefulHitsBuffer,
                        deferredImpulsesBuffer,
                        velocityProjectionHits
                    ),
                    Config = config,
                    Shape = shape,
                    Input = motorInput.ValueRO,
                    GameplayState = gameplayState,
                    ProcessStatefulHits = EventLookup.HasComponent(entity),
                };

                if (JumpLookup.HasComponent(entity))
                {
                    processor.HasJumpState = true;
                    processor.JumpState = JumpLookup[entity];
                }

                if (ForceLookup.HasComponent(entity) && ForceLookup.IsComponentEnabled(entity))
                {
                    processor.HasExternalForce = true;
                    processor.ExternalForce = ForceLookup[entity];
                }

                if (RootMotionLookup.HasComponent(entity))
                {
                    processor.HasRootMotion = true;
                    processor.RootMotion = RootMotionLookup[entity];
                }

                if (PendingLookup.HasComponent(entity) && PendingLookup.IsComponentEnabled(entity))
                {
                    var pending = PendingLookup[entity];
                    if (pending.HasVelocityOverride)
                    {
                        processor.HasPendingVelocityOverride = true;
                        processor.PendingVelocityOverride = pending.VelocityOverride;
                        pending.Flags &= unchecked((byte)~MotorPendingMotion.FlagHasVelocityOverride);
                        PendingLookup[entity] = pending;
                        if (pending.Flags == 0)
                        {
                            PendingLookup.SetComponentEnabled(entity, false);
                        }
                    }
                }

                processor.PhysicsUpdate(ref Context, ref BaseContext);

                // Clear one-shot input flags after consumption
                motorInput.ValueRW.JumpPressed = false;
                motorInput.ValueRW.JumpReleased = false;

                if (processor.HasJumpState)
                {
                    JumpLookup[entity] = processor.JumpState;
                }

                if (processor.HasExternalForce)
                {
                    ForceLookup[entity] = processor.ExternalForce;
                    ForceLookup.SetComponentEnabled(entity, false);
                }

                if (processor.HasRootMotion)
                {
                    RootMotionLookup[entity] = processor.RootMotion;
                }

                if (processor.EventChangedMask != 0 && EventLookup.HasComponent(entity))
                {
                    var evt = EventLookup[entity];
                    evt.ChangedMask |= processor.EventChangedMask;
                    if ((processor.EventChangedMask & MotorEventFlags.MaskLanded) != 0)
                    {
                        evt.LandingImpactSpeed = processor.LandingImpactSpeed;
                        evt.LandingPoint = processor.LandingPoint;
                        evt.LandingNormal = processor.LandingNormal;
                        evt.LandingSurface = processor.LandingSurface;
                        evt.LandingSlopeDegrees = processor.LandingSlopeDegrees;
                    }

                    EventLookup[entity] = evt;
                    EventLookup.SetComponentEnabled(entity, true);
                }
            }

            public bool OnChunkBegin(
                in ArchetypeChunk chunk,
                int unfilteredChunkIndex,
                bool useEnabledMask,
                in v128 chunkEnabledMask
            )
            {
                BaseContext.EnsureCreationOfTmpCollections();
                return true;
            }

            public void OnChunkEnd(
                in ArchetypeChunk chunk,
                int unfilteredChunkIndex,
                bool useEnabledMask,
                in v128 chunkEnabledMask,
                bool chunkWasExecuted
            ) { }
        }
    }

    public static class MovementFixedStepSync
    {
        public static void SyncToUnityFixedDeltaTime(World world, float fixedDeltaTime)
        {
            if (world == null || !world.IsCreated)
            {
                return;
            }

            var fixedGroup = world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>();
            if (fixedGroup != null && fixedDeltaTime > 0.0001f)
            {
                fixedGroup.Timestep = fixedDeltaTime;
            }
        }
    }

    [UpdateInGroup(typeof(AfterPhysicsSystemGroup))]
    internal partial class MovementDynamicPushSystem : SystemBase
    {
        [AutoStaticsCleanup]
        internal static System.Action<EntityManager, Entity, Entity, float3, float> CollisionHandler;

        private struct PushCandidate
        {
            public Entity EntityA;
            public Entity EntityB;
            public float3 Normal;
            public float EstimatedImpulse;
        }

        [BurstCompile]
        private struct CollectCollisionEventsJob : ICollisionEventsJob
        {
            [ReadOnly]
            public PhysicsWorld PhysicsWorld;
            public NativeList<PushCandidate> Candidates;

            public void Execute(CollisionEvent collisionEvent)
            {
                var details = collisionEvent.CalculateDetails(ref PhysicsWorld);
                Candidates.Add(
                    new PushCandidate
                    {
                        EntityA = collisionEvent.EntityA,
                        EntityB = collisionEvent.EntityB,
                        Normal = collisionEvent.Normal,
                        EstimatedImpulse = details.EstimatedImpulse,
                    }
                );
            }
        }

        private NativeList<PushCandidate> _candidates;

        protected override void OnCreate()
        {
            _candidates = new NativeList<PushCandidate>(16, Allocator.Persistent);
            RequireForUpdate<SimulationSingleton>();
            RequireForUpdate<PhysicsWorldSingleton>();
        }

        protected override void OnDestroy()
        {
            if (_candidates.IsCreated)
            {
                _candidates.Dispose();
            }
        }

        protected override void OnUpdate()
        {
            var handler = CollisionHandler;
            if (handler == null)
            {
                return;
            }

            _candidates.Clear();

            var physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>().PhysicsWorld;
            var simulation = SystemAPI.GetSingleton<SimulationSingleton>();

            var job = new CollectCollisionEventsJob { PhysicsWorld = physicsWorld, Candidates = _candidates };

            var handle = job.Schedule(simulation, Dependency);
            handle.Complete();
            Dependency = handle;

            if (_candidates.Length == 0)
            {
                return;
            }

            var em = EntityManager;
            for (var i = 0; i < _candidates.Length; i++)
            {
                var c = _candidates[i];
                handler(em, c.EntityA, c.EntityB, c.Normal, c.EstimatedImpulse);
            }
        }
    }
}
