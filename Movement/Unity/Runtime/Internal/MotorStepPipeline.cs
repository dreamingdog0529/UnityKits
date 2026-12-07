using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorStepPipeline
    {
        private const float FacingMinSpeed = 0.1f;
        private const float FlatGroundNormalYThreshold = 0.9999f;
        private const float MinTangentLengthSq = 0.000001f;
        private const float RisingStepAllowance = 0.02f;

        public void Execute(CharacterMotor motor, float dt)
        {
            PrepareStep(motor);
            UpdateCrouch(motor);
            NotifyBeforeStep(motor, dt);
            ApplyPlatformCarry(motor, dt);
            ComputeVelocities(
                motor,
                dt,
                out var owner,
                out var coreOwned,
                out var overrideActive,
                out var lastDesiredVelocity
            );
            MoveAndResolveCollisions(motor, dt);
            ApplyPhysicsPushes(motor, coreOwned, lastDesiredVelocity);
            ProjectVelocities(motor);
            UpdateGrounding(motor);
            UpdatePlatformAndWeight(motor);
            UpdateStatefulHits(motor);
            FinalizeStep(motor, dt, coreOwned, overrideActive, owner);
        }

        private static void PrepareStep(CharacterMotor motor)
        {
            var state = motor.State;
            state.BeginStep();

            // 希望方向はステップの先頭で一度だけ求め、全経路で同じ値を使う
            if (state.UseWorldInput)
            {
                state.DesiredDirection = state.WorldInput;
            }
            else
            {
                var frameRotation =
                    motor.ReferenceFrame != null
                        ? Quaternion.Euler(0f, motor.ReferenceFrame.eulerAngles.y, 0f)
                        : Quaternion.identity;
                state.DesiredDirection = frameRotation * new Vector3(state.Input.x, 0f, state.Input.y);
            }

            if (motor.PendingMotion.TryConsumeYaw(out var queuedYaw))
            {
                state.Yaw = queuedYaw;
            }

            if (motor.PendingMotion.TryConsumePosition(out var queuedPosition, out var isTeleport))
            {
                state.Position = queuedPosition;
                state.PoseWarpedThisStep = true;
                motor.ApplyPoseImmediate(state.Position, state.Rotation, state.CurrentHeight);
                motor.Platform.Clear();
                state.PlatformVelocity = Vector3.zero;
                motor.Grounding.Reset();
                if (isTeleport)
                {
                    state.ClearVelocity();
                    var ground = motor.ProbeGround(GroundProbe.ProbeDistance);
                    var grounded = ground.Found && ground.IsWalkable;
                    motor.ApplyTeleportGround(ground, grounded);
                }
            }
        }

        private static void UpdateCrouch(CharacterMotor motor)
        {
            motor.UpdateCrouchStep();
        }

        private static void NotifyBeforeStep(CharacterMotor motor, float dt)
        {
            var abilitySet = motor.AbilitySet;
            if (abilitySet.Count <= 0)
            {
                return;
            }

            var state = motor.State;
            var beforeContext = new AbilityContext(
                dt,
                state.Position,
                state.Velocity,
                state.KinematicVelocity,
                state.DynamicVelocity,
                state.DesiredDirection,
                state.IsGrounded,
                state.Ground,
                false,
                null
            );
            abilitySet.InvokeBeforeStep(in beforeContext);
        }

        private static void ApplyPlatformCarry(CharacterMotor motor, float dt)
        {
            var state = motor.State;
            if (!state.IsGrounded || !motor.GroundConstraintEnabled || !motor.Platform.HasPlatform)
            {
                return;
            }

            var carried = motor.Platform.Carry(state.Position, dt, motor.Settings.Platform, out var platformYawDelta);
            var carryDelta = carried - state.Position;
            if (carryDelta.sqrMagnitude > 0f)
            {
                motor.Hits.Clear();
                state.Position = motor.Solver.SlideMove(
                    motor.Physics,
                    state.Position,
                    carryDelta,
                    state.CurrentHeight,
                    motor.Settings,
                    motor.Hits,
                    false,
                    false
                );
            }

            state.Yaw += platformYawDelta;
            state.PlatformVelocity = motor.Platform.PointVelocity;
        }

        private static void ComputeVelocities(
            CharacterMotor motor,
            float dt,
            out MovementAbility owner,
            out bool coreOwned,
            out bool overrideActive,
            out Vector3 lastDesiredVelocity
        )
        {
            var state = motor.State;
            var abilitySet = motor.AbilitySet;
            owner = abilitySet.Count > 0 ? abilitySet.ResolveVelocityOwner() : null;
            coreOwned = owner == null;
            overrideActive = false;
            lastDesiredVelocity = Vector3.zero;

            // 速度の差し替えが予約されている間はその速度をそのまま使い、外力の予約も捨てる
            if (motor.PendingMotion.TryConsumeVelocityOverride(out var overrideVelocity))
            {
                overrideActive = true;
                state.KinematicVelocity = new Vector3(overrideVelocity.x, 0f, overrideVelocity.z);
                state.DynamicVelocity = new Vector3(0f, overrideVelocity.y, 0f);
                motor.Forces.Clear();
                if (overrideVelocity.y > 0f)
                {
                    state.JumpAscending = true;
                    motor.JumpController.NotifyImpulseDeparture();
                }
            }

            if (owner != null)
            {
                var velocityContext = new AbilityContext(
                    dt,
                    state.Position,
                    state.Velocity,
                    state.KinematicVelocity,
                    state.DynamicVelocity,
                    state.DesiredDirection,
                    state.IsGrounded,
                    state.Ground,
                    overrideActive,
                    owner
                );
                var computed = owner.ComputeVelocity(in velocityContext);
                state.KinematicVelocity = new Vector3(computed.x, 0f, computed.z);
                state.DynamicVelocity = new Vector3(0f, computed.y, 0f);
            }
            else
            {
                LocomotionController.ComputeVelocities(
                    state,
                    motor.Crouch.IsCrouching,
                    motor.GroundConstraintEnabled,
                    overrideActive,
                    dt,
                    motor.Settings,
                    motor.JumpController,
                    out lastDesiredVelocity,
                    out var jumped
                );
                if (jumped)
                {
                    state.JumpAscending = true;
                }
            }

            if (!overrideActive)
            {
                var deltaVelocity = motor.Forces.ConsumeDelta(dt, motor.Settings.Mass);
                if (deltaVelocity != Vector3.zero)
                {
                    state.DynamicVelocity += deltaVelocity;
                    if (state.Velocity.y > 0f)
                    {
                        state.JumpAscending = true;
                        motor.JumpController.NotifyImpulseDeparture();
                    }
                }
            }
        }

        private static void MoveAndResolveCollisions(CharacterMotor motor, float dt)
        {
            var state = motor.State;
            motor.Hits.Clear();

            var displacement = state.Velocity * dt + state.RootMotionDelta;
            state.RootMotionDelta = Vector3.zero;

            var originalY = displacement.y;
            var allowStepUp = state.IsGrounded && !state.JumpAscending && originalY <= RisingStepAllowance;
            var allowSnapDown =
                state.IsGrounded && motor.GroundConstraintEnabled && !state.JumpAscending && originalY <= 0f;

            if (allowSnapDown && state.Ground.Found && state.Ground.IsWalkable)
            {
                displacement = ReorientOnSlope(displacement, state.Ground.Normal);
            }

            state.Position = motor.Solver.SlideMove(
                motor.Physics,
                state.Position,
                displacement,
                state.CurrentHeight,
                motor.Settings,
                motor.Hits,
                allowStepUp,
                allowSnapDown,
                state.Ground,
                out var steppedUp,
                out var snappedDown
            );
            state.SteppedUpThisStep = steppedUp;
            state.SnappedDownThisStep = snappedDown;
        }

        private static Vector3 ReorientOnSlope(Vector3 displacement, Vector3 groundNormal)
        {
            if (groundNormal.y >= FlatGroundNormalYThreshold)
            {
                return displacement;
            }

            var horizontal = new Vector3(displacement.x, 0f, displacement.z);
            var horizontalSq = horizontal.sqrMagnitude;
            if (horizontalSq <= MinTangentLengthSq)
            {
                return displacement;
            }

            var right = Vector3.Cross(horizontal, Vector3.up);
            var tangent = Vector3.Cross(groundNormal, right);
            if (tangent.sqrMagnitude <= MinTangentLengthSq)
            {
                return displacement;
            }

            var aligned = tangent.normalized * Mathf.Sqrt(horizontalSq);
            return new Vector3(aligned.x, aligned.y + displacement.y, aligned.z);
        }

        private static void ApplyPhysicsPushes(CharacterMotor motor, bool coreOwned, Vector3 lastDesiredVelocity)
        {
            var velocity = motor.State.Velocity;
            var currentPlanar = new Vector3(velocity.x, 0f, velocity.z);
            var pushSource = velocity;
            if (coreOwned && lastDesiredVelocity.sqrMagnitude > currentPlanar.sqrMagnitude)
            {
                pushSource = lastDesiredVelocity;
            }

            motor.ApplyPushes(pushSource);
        }

        private static void ProjectVelocities(CharacterMotor motor)
        {
            var state = motor.State;
            var hits = motor.Hits;
            var settings = motor.Settings;

            // 着地の衝撃は投影の前に控える
            state.ImpactVelocityY = state.Velocity.y;

            for (var i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                state.KinematicVelocity = ProjectVelocityAgainstHit(state.KinematicVelocity, hit, settings);
                state.DynamicVelocity = ProjectVelocityAgainstHit(state.DynamicVelocity, hit, settings);
            }

            if (state.Velocity.y <= 0f)
            {
                state.JumpAscending = false;
            }
        }

        private static Vector3 ProjectVelocityAgainstHit(Vector3 velocity, MovementHit hit, MotorSettings settings)
        {
            if (Vector3.Dot(velocity, hit.Normal) >= 0f)
            {
                return velocity;
            }

            var planarSpeed = new Vector3(velocity.x, 0f, velocity.z).magnitude;
            if (
                hit.Normal.y > 0f
                && !MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings)
                && planarSpeed > Mathf.Abs(velocity.y)
            )
            {
                var horizontalNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z).normalized;
                var projectedPlanar = Vector3.ProjectOnPlane(new Vector3(velocity.x, 0f, velocity.z), horizontalNormal);
                return new Vector3(projectedPlanar.x, velocity.y, projectedPlanar.z);
            }

            return Vector3.ProjectOnPlane(velocity, hit.Normal);
        }

        private static void UpdateGrounding(CharacterMotor motor)
        {
            var state = motor.State;
            var wasGroundedBeforeProbe = state.IsGrounded;
            var probeDistance =
                state.IsGrounded && motor.GroundConstraintEnabled && !state.JumpAscending
                    ? Mathf.Max(GroundProbe.ProbeDistance, motor.Settings.Grounding.SnapDistance)
                    : GroundProbe.ProbeDistance;
            state.Ground = motor.ProbeGround(probeDistance);
            var grounded = state.Ground.Found && state.Ground.IsWalkable;
            if (!grounded && state.SteppedUpThisStep)
            {
                var stepGround = motor.GroundProbeInstance.ProbeAfterStep(
                    motor.Physics,
                    state.Position,
                    motor.Settings.Radius,
                    state.CurrentHeight,
                    motor.Settings
                );
                if (stepGround.Found && stepGround.IsWalkable)
                {
                    state.Ground = stepGround;
                    grounded = true;
                }
            }

            if (
                grounded
                && motor.GroundProbeInstance.IsMovingOffLedge(
                    motor.Physics,
                    state.Position,
                    state.CurrentHeight,
                    state.Ground,
                    state.Velocity,
                    motor.Settings
                )
            )
            {
                grounded = false;
            }

            if (
                grounded
                && !state.SnappedDownThisStep
                && state.WasGrounded
                && state.PreviousGround.Found
                && Vector3.Angle(state.PreviousGround.Normal, state.Ground.Normal)
                    > motor.Settings.Grounding.MaxDownwardSlopeChangeDegrees
                && state.Ground.Point.y < state.Position.y - state.CurrentHeight * 0.5f - 0.05f
            )
            {
                grounded = false;
            }

            if (state.JumpAscending && state.Velocity.y > 0f)
            {
                grounded = false;
            }

            grounded = motor.Grounding.Decide(grounded, state.IsGrounded, state.JumpAscending, state.Velocity.y);

            if (!motor.GroundConstraintEnabled)
            {
                grounded = false;
            }

            motor.SetGrounded(grounded);

            // 着地の通知はここでだけ出す。開始時やテレポートでの接地は通知されない
            if (!wasGroundedBeforeProbe && grounded && state.ImpactVelocityY < 0f)
            {
                motor.RaiseLanded(new LandingInfo(-state.ImpactVelocityY, state.Ground));
            }
        }

        private static void UpdatePlatformAndWeight(CharacterMotor motor)
        {
            var state = motor.State;
            var grounded = state.IsGrounded;
            if (!grounded || state.Ground.Surface == null || !motor.Platform.Track(state.Ground.Surface))
            {
                motor.Platform.Clear();
                if (grounded)
                {
                    state.PlatformVelocity = Vector3.zero;
                }
            }

            if (grounded && state.Ground.Surface != null && state.Ground.Surface.HasDynamicBody)
            {
                state.Ground.Surface.ApplyForce(
                    Vector3.down * (motor.Settings.Mass * Mathf.Abs(motor.Settings.Gravity))
                );
            }
        }

        private static void UpdateStatefulHits(CharacterMotor motor)
        {
            motor.UpdateStatefulHits();
        }

        private static void FinalizeStep(
            CharacterMotor motor,
            float dt,
            bool coreOwned,
            bool overrideActive,
            MovementAbility owner
        )
        {
            var state = motor.State;
            if (coreOwned && motor.JumpController.TickAfterStep(dt, state.IsGrounded, motor.Settings.Jump))
            {
                motor.RaiseRemainingJumpsChanged();
            }

            if (motor.AbilitySet.Count > 0)
            {
                var afterContext = new AbilityContext(
                    dt,
                    state.Position,
                    state.Velocity,
                    state.KinematicVelocity,
                    state.DynamicVelocity,
                    state.DesiredDirection,
                    state.IsGrounded,
                    state.Ground,
                    overrideActive,
                    owner
                );
                motor.AbilitySet.InvokeAfterStep(in afterContext);
            }

            if (state.RootMotionHasYaw)
            {
                state.Yaw += state.RootMotionYaw;
                state.RootMotionYaw = 0f;
                state.RootMotionHasYaw = false;
            }
            else
            {
                var velocity = state.Velocity;
                var planarVelocity = new Vector3(velocity.x, 0f, velocity.z);
                if (planarVelocity.magnitude > FacingMinSpeed)
                {
                    var targetYaw = Mathf.Atan2(planarVelocity.x, planarVelocity.z) * Mathf.Rad2Deg;
                    state.Yaw = Mathf.MoveTowardsAngle(state.Yaw, targetYaw, motor.Settings.RotationRateDegrees * dt);
                }
            }

            if (state.PoseWarpedThisStep)
            {
                motor.ApplyPoseImmediate(state.Position, state.Rotation, state.CurrentHeight);
            }
            else
            {
                motor.SyncPose(state.Position, state.Rotation, state.CurrentHeight);
            }
        }
    }
}
