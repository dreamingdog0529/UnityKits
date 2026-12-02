using UnityEngine;

namespace UnityKits.Movement
{
    public class LocomotionAbility : MovementAbility
    {
        public const int FallbackPriority = -1000;

        private const float GroundStickVelocity = -2f;

        public LocomotionAbility(LocomotionSettings settings)
        {
            Settings = settings;
        }

        public LocomotionSettings Settings { get; }

        public override int Priority => FallbackPriority;

        public override bool WantsVelocityOwnership => true;

        public Vector3 LastDesiredVelocity { get; private set; }

        public override AbilityVelocity ComputeVelocity(in AbilityStep step)
        {
            var crouch = Motor.GetAbility<CrouchAbility>();
            var maxSpeed = crouch != null && crouch.IsEnabled && crouch.IsCrouched ? crouch.Settings.CrouchSpeed : Settings.MaxSpeed;
            var desired = step.DesiredDirection * maxSpeed;
            LastDesiredVelocity = desired;

            if (step.VelocityOverrideActive)
            {
                return new AbilityVelocity(step.CurrentVelocity, false);
            }

            // 入力が無いときの減速は摩擦だけに任せる。空中でも入力が無ければ運動量を奪わないため
            var hasInput = desired.sqrMagnitude > 0f;
            float acceleration;
            float friction;
            if (step.IsGrounded)
            {
                acceleration = hasInput ? Settings.Acceleration : Settings.BrakingDeceleration;
                friction = hasInput ? 0f : Settings.GroundFriction;
            }
            else
            {
                acceleration = hasInput ? Settings.Acceleration * Settings.AirControl : 0f;
                friction = hasInput ? 0f : Settings.AirFriction;
            }

            var planar = MotorMath.StepPlanarVelocity(new Vector3(step.CurrentVelocity.x, 0f, step.CurrentVelocity.z), desired, acceleration, friction, step.DeltaTime);

            float vertical;
            var fromStick = false;
            var jump = Motor.GetAbility<JumpAbility>();
            if (jump != null && jump.IsEnabled && jump.TryTakeJumpImpulse(out var jumpImpulse))
            {
                vertical = jumpImpulse;
                Motor.NoteJumpTakeoff();
            }
            else if (step.IsGrounded && Motor.GroundConstraintEnabled)
            {
                vertical = GroundStickVelocity;
                fromStick = true;
            }
            else
            {
                vertical = MotorMath.StepFallSpeed(step.CurrentVelocity.y, step.Settings.Gravity, step.Settings.MaxFallSpeed, step.DeltaTime);
            }

            return new AbilityVelocity(new Vector3(planar.x, vertical, planar.z), fromStick);
        }
    }
}
