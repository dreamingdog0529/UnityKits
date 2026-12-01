using UnityEngine;

namespace UnityKits.Movement
{
    // 通常移動のアビリティ。歩行・走行の速度方針そのもので、他に速度を
    // 決めるアビリティが無いときの受け皿として、常に所有権を望む。
    public class LocomotionAbility : MovementAbility
    {
        // 他の所有希望者へ必ず譲るための最下位の優先度。
        public const int FallbackPriority = -1000;

        // 接地中に保つ張り付き速度（下向き）。
        private const float GroundStickVelocity = -2f;

        public LocomotionAbility(LocomotionSettings settings)
        {
            Settings = settings;
        }

        public LocomotionSettings Settings { get; }

        public override int Priority => FallbackPriority;

        public override bool WantsVelocityOwnership => true;

        // 直近の ComputeVelocity で求めた希望の水平速度。
        // ぶつかった相手を押す力の元としてモーターが読む。
        public Vector3 LastDesiredVelocity { get; private set; }

        public override AbilityVelocity ComputeVelocity(in AbilityStep step)
        {
            // しゃがんでいる間は最高速度が CrouchSpeed に下がる。
            var crouch = Motor.GetAbility<CrouchAbility>();
            var maxSpeed =
                crouch != null && crouch.IsEnabled && crouch.IsCrouched
                    ? crouch.Settings.CrouchSpeed
                    : Settings.MaxSpeed;
            var desired = step.DesiredDirection * maxSpeed;
            LastDesiredVelocity = desired;

            if (step.VelocityOverrideActive)
            {
                // 差し替えられた速度はそのまま使う。希望速度だけは押しのために残す。
                return new AbilityVelocity(step.CurrentVelocity, false);
            }

            // 水平速度の更新。摩擦は入力が無いときだけ効かせる（止まるときの減速用）。
            // 入力が無いときの減速は摩擦（と、設定された場合だけブレーキ減速度）だけに任せる。
            // 空中でも入力が無ければ運動量を奪わない。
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

            var planar = MotorMath.StepPlanarVelocity(
                new Vector3(step.CurrentVelocity.x, 0f, step.CurrentVelocity.z),
                desired,
                acceleration,
                friction,
                step.DeltaTime
            );

            // 鉛直速度。ジャンプ予約があればそれを最優先し、
            // 接地中は張り付き用の下向きを保ち、空中では重力を積算する。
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
                vertical = MotorMath.StepFallSpeed(
                    step.CurrentVelocity.y,
                    step.Settings.Gravity,
                    step.Settings.MaxFallSpeed,
                    step.DeltaTime
                );
            }

            return new AbilityVelocity(new Vector3(planar.x, vertical, planar.z), fromStick);
        }
    }
}
