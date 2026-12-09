using Unity.Burst;
using Unity.CharacterController;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Movement
{
    public struct UnityKitsCharacterUpdateContext
    {
        [ReadOnly]
        public ComponentLookup<SlopeLimitOverrideData> SlopeLimitOverrideLookup;

        [ReadOnly]
        public BufferLookup<MotorIgnoredEntity> IgnoredEntityLookup;

        public void OnSystemCreate(ref SystemState state)
        {
            SlopeLimitOverrideLookup = state.GetComponentLookup<SlopeLimitOverrideData>(true);
            IgnoredEntityLookup = state.GetBufferLookup<MotorIgnoredEntity>(true);
        }

        public void OnSystemUpdate(ref SystemState state)
        {
            SlopeLimitOverrideLookup.Update(ref state);
            IgnoredEntityLookup.Update(ref state);
        }
    }

    public struct UnityKitsCharacterProcessor : IKinematicCharacterProcessor<UnityKitsCharacterUpdateContext>
    {
        private const float FacingMinSpeedSq = 0.01f;
        private const float EdgeNormalInwardOffset = 0.005f;
        private const float EdgeNormalRayLift = 0.05f;
        private const float EdgeNormalRayDistance = 0.12f;

        public KinematicCharacterDataAccess CharacterDataAccess;
        public MotorConfig Config;
        public MotorShapeMeta Shape;
        public MotorInput Input;
        public RefRW<MotorGameplayState> GameplayState;
        public bool HasJumpState;
        public MotorJumpState JumpState;
        public bool HasExternalForce;
        public MotorExternalForce ExternalForce;
        public bool HasRootMotion;
        public MotorRootMotion RootMotion;
        public bool HasPendingVelocityOverride;
        public float3 PendingVelocityOverride;
        public bool ProcessStatefulHits;

        public byte EventChangedMask;
        public float LandingImpactSpeed;
        public float3 LandingPoint;
        public float3 LandingNormal;
        public Entity LandingSurface;
        public float LandingSlopeDegrees;

        public void PhysicsUpdate(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext
        )
        {
            ref var settings = ref Config.Settings.Value;
            ref var body = ref CharacterDataAccess.CharacterBody.ValueRW;
            ref var state = ref GameplayState.ValueRW;
            ref var position = ref CharacterDataAccess.LocalTransform.ValueRW.Position;
            var dt = baseContext.Time.DeltaTime;

            EventChangedMask = 0;
            var wasGroundedBeforeStep = body.IsGrounded;
            state.WasGrounded = wasGroundedBeforeStep;
            state.VelocityOverrideActive = false;

            // Sync grounding constraint flag into CharacterProperties
            var props = CharacterDataAccess.CharacterProperties.ValueRO;
            props.EvaluateGrounding = state.GroundConstraintEnabled;
            props.SnapToGround = state.GroundConstraintEnabled && settings.Grounding.SnapDistance > 0.01f;
            props.GroundSnappingDistance = settings.Grounding.SnapDistance;
            props.MaxGroundedSlopeDotProduct = settings.SlopeLimitCos;
            CharacterDataAccess.CharacterProperties.ValueRW = props;

            KinematicCharacterUtilities.Update_Initialize(
                in this,
                ref context,
                ref baseContext,
                ref body,
                CharacterDataAccess.CharacterHitsBuffer,
                CharacterDataAccess.DeferredImpulsesBuffer,
                CharacterDataAccess.VelocityProjectionHits,
                dt
            );

            if (settings.Platform.FollowMovement != 0 || settings.Platform.FollowRotation != 0)
            {
                var posBeforeParent = position;
                KinematicCharacterUtilities.Update_ParentMovement(
                    in this,
                    ref context,
                    ref baseContext,
                    CharacterDataAccess.CharacterEntity,
                    ref body,
                    CharacterDataAccess.CharacterProperties.ValueRO,
                    CharacterDataAccess.PhysicsCollider.ValueRO,
                    CharacterDataAccess.LocalTransform.ValueRO,
                    ref position,
                    body.WasGroundedBeforeCharacterUpdate
                );

                if (settings.Platform.FollowMovement == 0)
                {
                    position = posBeforeParent;
                }

                if (settings.Platform.FollowRotation != 0)
                {
                    var rotForward = math.rotate(body.RotationFromParent, new float3(0f, 0f, 1f));
                    state.Yaw += math.degrees(math.atan2(rotForward.x, rotForward.z));
                }
            }

            if (state.GroundConstraintEnabled)
            {
                KinematicCharacterUtilities.Update_Grounding(
                    in this,
                    ref context,
                    ref baseContext,
                    ref body,
                    CharacterDataAccess.CharacterEntity,
                    CharacterDataAccess.CharacterProperties.ValueRO,
                    CharacterDataAccess.PhysicsCollider.ValueRO,
                    CharacterDataAccess.LocalTransform.ValueRO,
                    CharacterDataAccess.VelocityProjectionHits,
                    CharacterDataAccess.CharacterHitsBuffer,
                    ref position
                );
            }
            else
            {
                body.IsGrounded = false;
                body.GroundHit = default;
            }

            // Detect grounding change before velocity computation for jump count refill and landing capture
            var groundedAfterProbe = body.IsGrounded;
            var landedDuringGrounding = !wasGroundedBeforeStep && groundedAfterProbe;
            var preLandingVelocityY = state.DynamicVelocity.y;
            if (groundedAfterProbe != wasGroundedBeforeStep)
            {
                EventChangedMask |= MotorEventFlags.MaskGroundedChanged;
                if (HasJumpState && JumpState.OnGroundedChanged(groundedAfterProbe, in settings.Jump))
                {
                    EventChangedMask |= MotorEventFlags.MaskJumpsChanged;
                }

                if (landedDuringGrounding && preLandingVelocityY < 0f)
                {
                    state.ImpactVelocityY = preLandingVelocityY;
                    RecordLanding(preLandingVelocityY, in body.GroundHit);
                }
            }

            HandleVelocity(dt, in baseContext.PhysicsWorld.CollisionWorld, ref body, ref state, in settings);

            var stepParams = BuildStepParams(in settings, in Shape);
            if (state.GroundConstraintEnabled)
            {
                KinematicCharacterUtilities.Update_PreventGroundingFromFutureSlopeChange(
                    in this,
                    ref context,
                    ref baseContext,
                    CharacterDataAccess.CharacterEntity,
                    ref body,
                    CharacterDataAccess.CharacterProperties.ValueRO,
                    CharacterDataAccess.PhysicsCollider.ValueRO,
                    in stepParams
                );
            }

            KinematicCharacterUtilities.Update_GroundPushing(
                in this,
                ref context,
                ref baseContext,
                ref body,
                CharacterDataAccess.CharacterProperties.ValueRO,
                CharacterDataAccess.LocalTransform.ValueRO,
                CharacterDataAccess.DeferredImpulsesBuffer,
                new float3(0f, settings.Gravity, 0f)
            );

            // Save pre-collision vertical speed for LandingInfo when grounding happens during movement
            if (!landedDuringGrounding)
            {
                state.ImpactVelocityY = body.RelativeVelocity.y;
            }

            var preMovePlanar = new float3(body.RelativeVelocity.x, 0f, body.RelativeVelocity.z);

            KinematicCharacterUtilities.Update_MovementAndDecollisions(
                in this,
                ref context,
                ref baseContext,
                CharacterDataAccess.CharacterEntity,
                ref body,
                CharacterDataAccess.CharacterProperties.ValueRO,
                CharacterDataAccess.PhysicsCollider.ValueRO,
                CharacterDataAccess.LocalTransform.ValueRO,
                CharacterDataAccess.VelocityProjectionHits,
                CharacterDataAccess.CharacterHitsBuffer,
                CharacterDataAccess.DeferredImpulsesBuffer,
                ref position
            );

            KinematicCharacterUtilities.Update_MovingPlatformDetection(ref baseContext, ref body);
            if (settings.Platform.InheritVelocityOnLeave != 0)
            {
                KinematicCharacterUtilities.Update_ParentMomentum(
                    ref baseContext,
                    ref body,
                    CharacterDataAccess.LocalTransform.ValueRO.Position
                );
            }
            else if (body.ParentEntity == Entity.Null)
            {
                body.ParentVelocity = float3.zero;
            }

            state.PlatformVelocity = body.ParentVelocity;

            if (ProcessStatefulHits)
            {
                KinematicCharacterUtilities.Update_ProcessStatefulCharacterHits(
                    CharacterDataAccess.CharacterHitsBuffer,
                    CharacterDataAccess.StatefulHitsBuffer
                );
                if (CharacterDataAccess.StatefulHitsBuffer.Length > 0)
                {
                    EventChangedMask |= MotorEventFlags.MaskContactChanged;
                }
            }

            // Sync post-collision planar velocity back into KinematicVelocity / DynamicVelocity
            var postMovePlanar = new float3(body.RelativeVelocity.x, 0f, body.RelativeVelocity.z);
            if (math.lengthsq(postMovePlanar - preMovePlanar) > 1e-6f)
            {
                SyncPostCollisionPlanarVelocity(in postMovePlanar, ref state);
            }

            // Sync post-collision vertical velocity back into DynamicVelocity
            if (!body.IsGrounded)
            {
                state.DynamicVelocity.y = body.RelativeVelocity.y;
            }
            else
            {
                state.DynamicVelocity.y = 0f;
            }

            if (body.RelativeVelocity.y <= 0f)
            {
                state.JumpAscending = false;
            }

            // Events: GroundedChanged / Landed for transitions occurring after the initial ground probe
            if (body.IsGrounded != groundedAfterProbe)
            {
                EventChangedMask |= MotorEventFlags.MaskGroundedChanged;
                if (HasJumpState && JumpState.OnGroundedChanged(body.IsGrounded, in settings.Jump))
                {
                    EventChangedMask |= MotorEventFlags.MaskJumpsChanged;
                }

                if (
                    !groundedAfterProbe
                    && body.IsGrounded
                    && state.ImpactVelocityY < 0f
                    && (EventChangedMask & MotorEventFlags.MaskLanded) == 0
                )
                {
                    RecordLanding(state.ImpactVelocityY, in body.GroundHit);
                }
            }

            if (HasJumpState && JumpState.TickAfterStep(dt, body.IsGrounded, in settings.Jump))
            {
                EventChangedMask |= MotorEventFlags.MaskJumpsChanged;
            }

            // Yaw update (RootMotion or movement direction follow)
            if (HasRootMotion && RootMotion.HasYaw != 0)
            {
                state.Yaw += RootMotion.DeltaYaw;
                RootMotion.DeltaYaw = 0f;
                RootMotion.HasYaw = 0;
            }
            else
            {
                var planarVel = new float3(
                    state.KinematicVelocity.x + state.DynamicVelocity.x,
                    0f,
                    state.KinematicVelocity.z + state.DynamicVelocity.z
                );
                if (math.lengthsq(planarVel) > FacingMinSpeedSq)
                {
                    var targetYaw = math.degrees(math.atan2(planarVel.x, planarVel.z));
                    state.Yaw = MoveTowardsAngle(state.Yaw, targetYaw, settings.RotationRateDegrees * dt);
                }
            }

            CharacterDataAccess.LocalTransform.ValueRW.Rotation = quaternion.RotateY(math.radians(state.Yaw));
        }

        private void RecordLanding(float impactVelocityY, in BasicHit groundHit)
        {
            EventChangedMask |= MotorEventFlags.MaskLanded;
            LandingImpactSpeed = -impactVelocityY;
            LandingPoint = groundHit.Position;
            LandingNormal = groundHit.Normal;
            LandingSurface = groundHit.Entity;
            LandingSlopeDegrees = math.degrees(math.acos(math.clamp(groundHit.Normal.y, -1f, 1f)));
        }

        private static void SyncPostCollisionPlanarVelocity(in float3 postPlanar, ref MotorGameplayState state)
        {
            if (math.lengthsq(postPlanar) <= 1e-8f)
            {
                state.KinematicVelocity = float3.zero;
                state.DynamicVelocity.x = 0f;
                state.DynamicVelocity.z = 0f;
                return;
            }

            var kinLen = math.length(new float3(state.KinematicVelocity.x, 0f, state.KinematicVelocity.z));
            var dynLen = math.length(new float3(state.DynamicVelocity.x, 0f, state.DynamicVelocity.z));
            var totalLen = kinLen + dynLen;
            var kinRatio = totalLen > 1e-6f ? kinLen / totalLen : 1f;
            state.KinematicVelocity = postPlanar * kinRatio;
            var dynPlanar = postPlanar * (1f - kinRatio);
            state.DynamicVelocity.x = dynPlanar.x;
            state.DynamicVelocity.z = dynPlanar.z;
        }

        private void HandleVelocity(
            float dt,
            in CollisionWorld world,
            ref KinematicCharacterBody body,
            ref MotorGameplayState state,
            in MotorSettingsBlob settings
        )
        {
            var overrideActive = HasPendingVelocityOverride;
            if (overrideActive)
            {
                state.VelocityOverrideActive = true;
                state.KinematicVelocity = new float3(PendingVelocityOverride.x, 0f, PendingVelocityOverride.z);
                state.DynamicVelocity = new float3(0f, PendingVelocityOverride.y, 0f);
                if (PendingVelocityOverride.y > 0f)
                {
                    state.JumpAscending = true;
                    body.IsGrounded = false;
                    if (HasJumpState)
                    {
                        JumpState.NotifyImpulseDeparture();
                    }
                }
            }

            var hasJumpImpulse = false;
            var jumpImpulse = 0f;
            if (!overrideActive && HasJumpState)
            {
                if (Input.JumpPressed && JumpState.PressJump(in settings.Jump))
                {
                    EventChangedMask |= MotorEventFlags.MaskJumpsChanged;
                }

                if (Input.JumpReleased)
                {
                    JumpState.ReleaseJump(in settings.Jump, ref state.DynamicVelocity.y);
                }

                if (JumpState.TryTakeJumpImpulse(in settings.Jump, out jumpImpulse))
                {
                    hasJumpImpulse = true;
                    state.JumpAscending = true;
                    body.IsGrounded = false;
                }
            }

            var desiredDir = new float3(Input.DesiredDirection.x, 0f, Input.DesiredDirection.z);
            if (!math.all(math.isfinite(desiredDir)))
            {
                desiredDir = float3.zero;
            }
            else
            {
                var desiredDirSq = math.lengthsq(desiredDir);
                if (desiredDirSq > 1f)
                {
                    desiredDir *= math.rsqrt(desiredDirSq);
                }
            }

            MotorMathBurst.StepLocomotionVelocities(
                in desiredDir,
                ref state.KinematicVelocity,
                ref state.DynamicVelocity,
                body.IsGrounded,
                state.IsCrouching,
                state.GroundConstraintEnabled,
                state.JumpAscending,
                overrideActive,
                hasJumpImpulse,
                jumpImpulse,
                dt,
                in settings.Locomotion,
                settings.Crouch.MaxSpeed,
                settings.Gravity,
                settings.MaxFallSpeed,
                out _
            );

            if (!overrideActive && HasExternalForce)
            {
                var deltaV = ExternalForce.ConsumeDelta(dt, settings.Mass);
                if (math.lengthsq(deltaV) > 0f)
                {
                    state.DynamicVelocity += deltaV;
                    if (state.Velocity.y > 0f)
                    {
                        state.JumpAscending = true;
                        body.IsGrounded = false;
                        if (HasJumpState)
                        {
                            JumpState.NotifyImpulseDeparture();
                        }
                    }
                }
            }

            var totalPlanar = new float3(
                state.KinematicVelocity.x + state.DynamicVelocity.x,
                0f,
                state.KinematicVelocity.z + state.DynamicVelocity.z
            );
            if (HasRootMotion && dt > 0f && math.lengthsq(RootMotion.DeltaPosition) > 0f)
            {
                var rootVel = RootMotion.DeltaPosition / dt;
                totalPlanar += new float3(rootVel.x, 0f, rootVel.z);
                state.DynamicVelocity.y += rootVel.y;
                RootMotion.DeltaPosition = float3.zero;
            }

            if (body.IsGrounded && !state.JumpAscending)
            {
                var reoriented = MathUtilities.ReorientVectorOnPlaneAlongDirection(
                    totalPlanar,
                    body.GroundHit.Normal,
                    body.GroundingUp
                );
                var planarDesired = math.length(totalPlanar);
                if (planarDesired > 0.001f && body.GroundHit.Normal.y > 0.01f && body.GroundHit.Normal.y < 0.999f)
                {
                    var resolved = ResolveSurfaceNormal(
                        in world,
                        body.GroundHit.Position,
                        body.GroundHit.Normal,
                        body.GroundHit.Entity
                    );
                    if (resolved.y > body.GroundHit.Normal.y + 0.001f)
                    {
                        var reorientedPlanar = math.length(new float3(reoriented.x, 0f, reoriented.z));
                        if (reorientedPlanar > 0.001f)
                        {
                            reoriented *= planarDesired / reorientedPlanar;
                        }
                    }
                }

                body.RelativeVelocity = reoriented;
            }
            else
            {
                body.RelativeVelocity = new float3(totalPlanar.x, state.DynamicVelocity.y, totalPlanar.z);
            }
        }

        private static BasicStepAndSlopeHandlingParameters BuildStepParams(
            in MotorSettingsBlob settings,
            in MotorShapeMeta shape
        )
        {
            return new BasicStepAndSlopeHandlingParameters
            {
                StepHandling = settings.Step.MaxStepHeight > 0.001f,
                MaxStepHeight = settings.Step.MaxStepHeight,
                ExtraStepChecksDistance = settings.Step.ExtraStepCheckDistance,
                CharacterWidthForStepGroundingCheck = shape.CharacterWidth,
                PreventGroundingWhenMovingTowardsNoGrounding =
                    settings.Grounding.CancelGroundingWhenMovingOffLedge != 0,
                HasMaxDownwardSlopeChangeAngle = settings.Grounding.MaxDownwardSlopeChangeDegrees < 89.9f,
                MaxDownwardSlopeChangeAngle = settings.Grounding.MaxDownwardSlopeChangeDegrees,
                ConstrainVelocityToGroundPlane = true,
            };
        }

        private static float MoveTowardsAngle(float current, float target, float maxDelta)
        {
            var delta = ((target - current + 540f) % 360f) - 180f;
            if (delta < -180f)
            {
                delta += 360f;
            }

            if (math.abs(delta) <= maxDelta)
            {
                return target;
            }

            return current + math.sign(delta) * maxDelta;
        }

        private struct EntityOnlyRayCollector : ICollector<RaycastHit>
        {
            public Entity TargetEntity;
            public Entity IgnoreEntity;
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits { get; private set; }
            public RaycastHit ClosestHit;

            public EntityOnlyRayCollector(Entity targetEntity, Entity ignoreEntity)
            {
                TargetEntity = targetEntity;
                IgnoreEntity = ignoreEntity;
                MaxFraction = 1f;
                NumHits = 0;
                ClosestHit = default;
            }

            public bool AddHit(RaycastHit hit)
            {
                if (hit.Entity == IgnoreEntity)
                {
                    return false;
                }

                if (TargetEntity != Entity.Null && hit.Entity != TargetEntity)
                {
                    return false;
                }

                if (hit.Fraction < MaxFraction)
                {
                    MaxFraction = hit.Fraction;
                    ClosestHit = hit;
                    NumHits = 1;
                    return true;
                }

                return false;
            }
        }

        private float3 ResolveSurfaceNormal(
            in CollisionWorld world,
            float3 hitPoint,
            float3 hitNormal,
            Entity hitEntity
        )
        {
            var horizontal = new float3(hitNormal.x, 0f, hitNormal.z);
            var horizSq = math.lengthsq(horizontal);
            if (horizSq < 0.0001f)
            {
                return hitNormal;
            }

            var inward = -horizontal * math.rsqrt(horizSq);
            var start = new float3(
                hitPoint.x + inward.x * EdgeNormalInwardOffset,
                hitPoint.y + EdgeNormalRayLift,
                hitPoint.z + inward.z * EdgeNormalInwardOffset
            );
            var collisionLayers = Config.Settings.Value.CollisionLayers;
            var layerMask = collisionLayers != 0u ? collisionLayers : ~0u;
            var filter = new CollisionFilter
            {
                BelongsTo = layerMask,
                CollidesWith = layerMask,
                GroupIndex = 0,
            };
            var input = new RaycastInput
            {
                Start = start,
                End = start + new float3(0f, -EdgeNormalRayDistance, 0f),
                Filter = filter,
            };

            var collector = new EntityOnlyRayCollector(hitEntity, CharacterDataAccess.CharacterEntity);
            if (
                world.CastRay(input, ref collector)
                && collector.NumHits > 0
                && collector.ClosestHit.SurfaceNormal.y > hitNormal.y
            )
            {
                return collector.ClosestHit.SurfaceNormal;
            }

            return hitNormal;
        }

        private static bool IsEntityIgnored(in BufferLookup<MotorIgnoredEntity> lookup, Entity source, Entity target)
        {
            if (target == Entity.Null || !lookup.HasBuffer(source))
            {
                return false;
            }

            var buffer = lookup[source];
            for (var i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].Target == target)
                {
                    return true;
                }
            }

            return false;
        }

        #region IKinematicCharacterProcessor

        public void UpdateGroundingUp(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext
        )
        {
            ref var body = ref CharacterDataAccess.CharacterBody.ValueRW;
            body.GroundingUp = new float3(0f, 1f, 0f);
        }

        public bool CanCollideWithHit(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext,
            in BasicHit hit
        )
        {
            if (!PhysicsUtilities.IsCollidable(hit.Material))
            {
                return false;
            }

            var self = CharacterDataAccess.CharacterEntity;
            if (
                IsEntityIgnored(in context.IgnoredEntityLookup, self, hit.Entity)
                || IsEntityIgnored(in context.IgnoredEntityLookup, hit.Entity, self)
            )
            {
                return false;
            }

            return true;
        }

        public bool IsGroundedOnHit(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext,
            in BasicHit hit,
            int groundingEvaluationType
        )
        {
            ref var settings = ref Config.Settings.Value;
            var props = CharacterDataAccess.CharacterProperties.ValueRO;
            if (hit.Entity != Entity.Null && context.SlopeLimitOverrideLookup.HasComponent(hit.Entity))
            {
                props.MaxGroundedSlopeDotProduct = context.SlopeLimitOverrideLookup[hit.Entity].SlopeLimitCos;
            }

            var stepParams = BuildStepParams(in settings, in Shape);
            return KinematicCharacterUtilities.Default_IsGroundedOnHit(
                in this,
                ref context,
                ref baseContext,
                CharacterDataAccess.CharacterEntity,
                CharacterDataAccess.PhysicsCollider.ValueRO,
                CharacterDataAccess.CharacterBody.ValueRO,
                in props,
                in hit,
                in stepParams,
                groundingEvaluationType
            );
        }

        public void OnMovementHit(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext,
            ref KinematicCharacterHit hit,
            ref float3 remainingMovementDirection,
            ref float remainingMovementLength,
            float3 originalVelocityDirection,
            float hitDistance
        )
        {
            ref var settings = ref Config.Settings.Value;
            ref var body = ref CharacterDataAccess.CharacterBody.ValueRW;
            ref var pos = ref CharacterDataAccess.LocalTransform.ValueRW.Position;
            var stepParams = BuildStepParams(in settings, in Shape);

            KinematicCharacterUtilities.Default_OnMovementHit(
                in this,
                ref context,
                ref baseContext,
                ref body,
                CharacterDataAccess.CharacterEntity,
                CharacterDataAccess.CharacterProperties.ValueRO,
                CharacterDataAccess.PhysicsCollider.ValueRO,
                CharacterDataAccess.LocalTransform.ValueRO,
                ref pos,
                CharacterDataAccess.VelocityProjectionHits,
                ref hit,
                ref remainingMovementDirection,
                ref remainingMovementLength,
                originalVelocityDirection,
                hitDistance,
                stepParams.StepHandling,
                stepParams.MaxStepHeight,
                stepParams.CharacterWidthForStepGroundingCheck
            );
        }

        public void OverrideDynamicHitMasses(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext,
            ref PhysicsMass characterMass,
            ref PhysicsMass otherMass,
            BasicHit hit
        )
        {
            var mass = Config.Settings.Value.Mass;
            if (mass >= 0.001f)
            {
                characterMass.InverseMass = 1f / mass;
            }
        }

        public void ProjectVelocityOnHits(
            ref UnityKitsCharacterUpdateContext context,
            ref KinematicCharacterUpdateContext baseContext,
            ref float3 velocity,
            ref bool characterIsGrounded,
            ref BasicHit characterGroundHit,
            in DynamicBuffer<KinematicVelocityProjectionHit> velocityProjectionHits,
            float3 originalVelocityDirection
        )
        {
            var planarBefore = math.length(new float3(velocity.x, 0f, velocity.z));
            KinematicCharacterUtilities.Default_ProjectVelocityOnHits(
                ref velocity,
                ref characterIsGrounded,
                ref characterGroundHit,
                in velocityProjectionHits,
                originalVelocityDirection,
                true,
                in CharacterDataAccess.CharacterBody.ValueRO
            );

            // Prevent vertical climb speed from converting into excess horizontal speed upon cresting a step.
            if (characterIsGrounded && planarBefore > 0.001f)
            {
                var planarAfter = math.length(new float3(velocity.x, 0f, velocity.z));
                if (planarAfter > planarBefore)
                {
                    velocity *= planarBefore / planarAfter;
                }
            }
        }

        #endregion
    }
}
