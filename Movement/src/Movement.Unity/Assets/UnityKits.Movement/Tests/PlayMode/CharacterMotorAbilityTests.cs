using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorAbilityTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        // 呼び出し回数を数え、ステップごとに固定の変位を足すだけの観察用アビリティ。
        private sealed class ProbeAbility : MovementAbility
        {
            public int AttachCount;
            public int DetachCount;
            public int StepStartCount;
            public int StepEndCount;
            public int DisplacementCount;
            public int TeleportedCount;
            public int ImpulseDepartureCount;
            public Vector3 DisplacementPerStep;
            public readonly List<bool> GroundedChanges = new List<bool>();
            public readonly List<bool> StepStartOverride = new List<bool>();
            public readonly List<bool> DisplacementOverride = new List<bool>();
            public readonly List<bool> StepEndOverride = new List<bool>();
            public readonly List<bool> StepEndGrounded = new List<bool>();
            public readonly List<bool> StepEndMotorGrounded = new List<bool>();

            public override void OnAttach()
            {
                AttachCount++;
            }

            public override void OnDetach()
            {
                DetachCount++;
            }

            public override void OnStepStart(in AbilityStep step)
            {
                StepStartCount++;
                StepStartOverride.Add(step.VelocityOverrideActive);
            }

            public override void AccumulateDisplacement(
                in AbilityStep step,
                ref Vector3 displacement
            )
            {
                DisplacementCount++;
                DisplacementOverride.Add(step.VelocityOverrideActive);
                displacement += DisplacementPerStep;
            }

            public override void OnGroundedChanged(bool grounded)
            {
                GroundedChanges.Add(grounded);
            }

            public override void OnTeleported()
            {
                TeleportedCount++;
            }

            public override void OnImpulseDeparture()
            {
                ImpulseDepartureCount++;
            }

            public override void OnStepEnd(in AbilityStep step)
            {
                StepEndCount++;
                StepEndOverride.Add(step.VelocityOverrideActive);
                StepEndGrounded.Add(step.IsGrounded);
                StepEndMotorGrounded.Add(Motor.IsGrounded);
            }
        }

        private sealed class OtherAbility : MovementAbility { }

        // テレポートの知らせの中で、指定したアビリティを取り外す観察用アビリティ。
        private sealed class RemovingProbeAbility : MovementAbility
        {
            public readonly List<MovementAbility> ToRemove = new List<MovementAbility>();
            public int TeleportedCount;

            public override void OnTeleported()
            {
                TeleportedCount++;
                var motor = Motor;
                foreach (var target in ToRemove)
                {
                    motor.RemoveAbility(target);
                }
            }
        }

        // 固定の速度を返し続ける、速度の所有を望むアビリティ。
        private sealed class ConstantVelocityAbility : MovementAbility
        {
            private readonly int _priority;
            private readonly Vector3 _velocity;

            public ConstantVelocityAbility(int priority, Vector3 velocity)
            {
                _priority = priority;
                _velocity = velocity;
            }

            public override int Priority => _priority;

            public override bool WantsVelocityOwnership => true;

            public override AbilityVelocity ComputeVelocity(in AbilityStep step)
            {
                return new AbilityVelocity(_velocity, false);
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                UnityEngine.Object.Destroy(obj);
            }

            _created.Clear();
        }

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return obj;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        private CharacterMotor CreateConfiguredMotor(
            Vector3 position,
            System.Action<MotorSettings> configure
        )
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            obj.SetActive(false);
            var motor = obj.AddComponent<CharacterMotor>();
            configure(motor.Settings);
            obj.SetActive(true);
            return motor;
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Ability_AddRemove_LifecycleCallbacks()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            var probe = new ProbeAbility();
            Assert.Throws<ArgumentNullException>(() => motor.AddAbility(null));

            Assert.That(motor.AddAbility(probe), Is.True);
            Assert.That(probe.AttachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.SameAs(motor));
            Assert.That(motor.GetAbility<ProbeAbility>(), Is.SameAs(probe));

            Assert.That(motor.AddAbility(probe), Is.False);
            Assert.That(probe.AttachCount, Is.EqualTo(1));

            Assert.That(motor.RemoveAbility(probe), Is.True);
            Assert.That(probe.DetachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.Null);
            Assert.That(motor.GetAbility<ProbeAbility>(), Is.Null);

            Assert.That(motor.RemoveAbility(probe), Is.False);
            Assert.That(probe.DetachCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Ability_GetAbility_FindsByType()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(1);

            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            Assert.That(motor.GetAbility<ProbeAbility>(), Is.SameAs(probe));
            Assert.That(motor.GetAbility<OtherAbility>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator Ability_AddedBeforeAwake_SurvivesActivation()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            obj.SetActive(false);
            var motor = obj.AddComponent<CharacterMotor>();

            var probe = new ProbeAbility();
            Assert.That(motor.AddAbility(probe), Is.True);
            Assert.That(probe.AttachCount, Is.EqualTo(1));

            obj.SetActive(true);
            yield return WaitSteps(3);

            Assert.That(motor.GetAbility<ProbeAbility>(), Is.SameAs(probe));
            Assert.That(probe.AttachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.SameAs(motor));
            Assert.That(probe.StepStartCount, Is.GreaterThan(0));

            // 標準のアビリティ3つも、事前登録と並んで揃っている。
            Assert.That(motor.GetAbility<LocomotionAbility>(), Is.Not.Null);
            Assert.That(motor.GetAbility<JumpAbility>(), Is.Not.Null);
            Assert.That(motor.GetAbility<CrouchAbility>(), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator Ability_DisplacementHook_MovesMotor()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var probe = new ProbeAbility { DisplacementPerStep = new Vector3(0f, 0f, 0.1f) };
            motor.AddAbility(probe);
            var startZ = motor.transform.position.z;
            var countBefore = probe.DisplacementCount;

            yield return WaitSteps(10);

            Assert.That(probe.DisplacementCount - countBefore, Is.EqualTo(10));
            Assert.That(motor.transform.position.z - startZ, Is.EqualTo(1f).Within(0.2f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Ability_GroundedChangedHook_FiresOnLanding()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 4f, 0f));
            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True);
            yield return WaitSteps(5);
            Assert.That(probe.GroundedChanges.Count, Is.EqualTo(1));
            Assert.That(probe.GroundedChanges[0], Is.True);
        }

        [UnityTest]
        public IEnumerator Ability_Disabled_SkipsHooks()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var probe = new ProbeAbility { DisplacementPerStep = new Vector3(0f, 0f, 0.1f) };
            probe.IsEnabled = false;
            motor.AddAbility(probe);
            var startZ = motor.transform.position.z;

            yield return WaitSteps(10);
            Assert.That(probe.DisplacementCount, Is.EqualTo(0));
            Assert.That(probe.StepStartCount, Is.EqualTo(0));
            Assert.That(motor.transform.position.z - startZ, Is.LessThan(0.05f));

            probe.IsEnabled = true;
            yield return WaitSteps(10);
            Assert.That(probe.DisplacementCount, Is.GreaterThan(0));
            Assert.That(motor.transform.position.z - startZ, Is.GreaterThan(0.5f));
        }

        [UnityTest]
        public IEnumerator Ability_DestroyMotor_DetachesAbilities()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(2);

            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            UnityEngine.Object.Destroy(motor.gameObject);
            yield return null;
            yield return null;

            Assert.That(probe.DetachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.Null);
        }

        [UnityTest]
        public IEnumerator JumpAbility_IsDefaultRegistered()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(1);

            var jump = motor.GetAbility<JumpAbility>();
            Assert.That(jump, Is.Not.Null);
            Assert.That(jump.Settings, Is.SameAs(motor.Settings.Jump));
        }

        [UnityTest]
        public IEnumerator JumpAbility_Removed_JumpDoesNothing()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            var control = CreateMotor(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(control.IsGrounded, Is.True);

            var jump = motor.GetAbility<JumpAbility>();
            Assert.That(motor.RemoveAbility(jump), Is.True);

            motor.Jump();
            control.Jump();
            yield return WaitSteps(2);

            // 対照側は跳び、外した側は張り付きのまま地面に残る。
            Assert.That(control.Velocity.y, Is.GreaterThan(3f));
            Assert.That(motor.Velocity.y, Is.LessThan(1f));

            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Ability_OwnershipTieBreak_EarliestRegisteredWins()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var first = new ConstantVelocityAbility(0, new Vector3(2f, 0f, 0f));
            var second = new ConstantVelocityAbility(0, new Vector3(0f, 0f, 2f));
            motor.AddAbility(first);
            motor.AddAbility(second);

            yield return WaitSteps(3);
            Assert.That(motor.Velocity.x, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.Velocity.z, Is.EqualTo(0f).Within(0.1f));

            yield return WaitSteps(3);
            Assert.That(motor.Velocity.x, Is.EqualTo(2f).Within(0.1f));

            Assert.That(motor.RemoveAbility(first), Is.True);
            yield return WaitSteps(3);
            Assert.That(motor.Velocity.z, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.Velocity.x, Is.EqualTo(0f).Within(0.1f));
        }

        [UnityTest]
        public IEnumerator Ability_HigherPriorityOwnerWins()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.AddAbility(new ConstantVelocityAbility(0, new Vector3(0f, 0f, 2f)));
            motor.AddAbility(new ConstantVelocityAbility(10, new Vector3(2f, 0f, 0f)));

            yield return WaitSteps(3);
            Assert.That(motor.Velocity.x, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.Velocity.z, Is.EqualTo(0f).Within(0.1f));
        }

        [UnityTest]
        public IEnumerator Ability_NoOwner_VelocityPassesThrough()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var locomotion = motor.GetAbility<LocomotionAbility>();
            Assert.That(locomotion, Is.Not.Null);
            Assert.That(motor.RemoveAbility(locomotion), Is.True);

            var start = motor.transform.position;
            motor.Move(Vector2.up);
            yield return WaitSteps(20);

            // 速度を決める者がいなければ、入力があっても速度は育たず、その場に残る。
            Assert.That((motor.transform.position - start).magnitude, Is.LessThan(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
            var planar = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(planar, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator ReaddedJumpAbility_HasNoStalePending()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // 予約を作ってから付け直す。前の登録の予約は持ち越されない。
            motor.Jump();
            var old = motor.GetAbility<JumpAbility>();
            Assert.That(motor.RemoveAbility(old), Is.True);
            var fresh = new JumpAbility(motor.Settings.Jump);
            motor.AddAbility(fresh);

            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));

            // 接地したまま付け直しても、回数はその場で戻っている。
            Assert.That(fresh.RemainingJumps, Is.EqualTo(2));

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator DisabledJumpAbility_IgnoresPresses()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var jump = motor.GetAbility<JumpAbility>();
            jump.IsEnabled = false;
            motor.Jump();
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.Velocity.y, Is.LessThan(1f));

            jump.IsEnabled = true;
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator Ability_OverrideFlag_ReachesLaterHooks()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            motor.Launch(new Vector3(0f, 3f, 0f));
            yield return WaitSteps(1);

            // 差し替えの印は、速度決定だけでなく変位とステップ終了のフックにも届く。
            Assert.That(probe.StepStartOverride.Count, Is.EqualTo(1));
            Assert.That(probe.StepStartOverride[0], Is.False);
            Assert.That(probe.DisplacementOverride[0], Is.True);
            Assert.That(probe.StepEndOverride[0], Is.True);

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(3);
            var index = probe.StepStartOverride.Count;
            motor.SetVelocity(new Vector3(0f, 2f, 0f));
            yield return WaitSteps(1);

            Assert.That(probe.StepStartOverride[index], Is.False);
            Assert.That(probe.DisplacementOverride[index], Is.True);
            Assert.That(probe.StepEndOverride[index], Is.True);
        }

        [UnityTest]
        public IEnumerator Ability_StepEnd_SeesEnteringGrounded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 4f, 0f));
            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True);

            // 着地したステップの終了フックでは、ステップに入った時点の接地（false）が見える。
            var landingIndex = probe.StepEndMotorGrounded.IndexOf(true);
            Assert.That(landingIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(probe.StepEndGrounded[landingIndex], Is.False);

            // 跳んで離れるステップでは逆になる。
            probe.StepEndGrounded.Clear();
            probe.StepEndMotorGrounded.Clear();
            motor.Jump();
            for (var i = 0; i < 200 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            var takeoffIndex = probe.StepEndMotorGrounded.IndexOf(false);
            Assert.That(takeoffIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(probe.StepEndGrounded[takeoffIndex], Is.True);
        }

        [UnityTest]
        public IEnumerator Ability_SameInstance_CannotAttachToTwoMotors()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motorA = CreateMotor(new Vector3(0f, 1f, 0f));
            var motorB = CreateMotor(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(1);

            var probe = new ProbeAbility();
            Assert.That(motorA.AddAbility(probe), Is.True);
            Assert.That(motorB.AddAbility(probe), Is.False);
            Assert.That(probe.Motor, Is.SameAs(motorA));
            Assert.That(probe.AttachCount, Is.EqualTo(1));
            Assert.That(motorA.GetAbility<ProbeAbility>(), Is.SameAs(probe));
            Assert.That(motorB.GetAbility<ProbeAbility>(), Is.Null);

            // 外せば別のモーターへ付け直せる。
            Assert.That(motorA.RemoveAbility(probe), Is.True);
            Assert.That(motorB.AddAbility(probe), Is.True);
            Assert.That(probe.Motor, Is.SameAs(motorB));
        }

        [UnityTest]
        public IEnumerator DisabledJumpAbility_LandingWhileDisabled_RefillsOnEnable()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.IsGrounded, Is.False);

            // 空中で無効化し、そのまま着地する。接地の通知は届かない。
            var jump = motor.GetAbility<JumpAbility>();
            jump.IsEnabled = false;
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True);

            // 有効化した時点で、今の接地状態に合わせて回数が戻る。
            jump.IsEnabled = true;
            Assert.That(jump.RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator DisabledJumpAbility_WalkOffWhileDisabled_CoyoteExpiresAfterEnable()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 8f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.JumpBufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // 接地中に無効化してから歩いて落ちる。離れた通知は届かない。
            var jump = motor.GetAbility<JumpAbility>();
            jump.IsEnabled = false;
            motor.Move(Vector2.up);
            for (var i = 0; i < 200 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.False);
            motor.Move(Vector2.zero);

            // 空中で有効化したら、そこからコヨーテの猶予が数えられ、過ぎれば跳べない。
            jump.IsEnabled = true;
            yield return WaitSteps(20);
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
        }

        [UnityTest]
        public IEnumerator JumpAbility_MaxJumpsEdit_AppliesFromNextGrounding()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
            });
            yield return WaitSteps(3);
            Assert.That(motor.GetAbility<JumpAbility>().RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.IsGrounded, Is.False);

            // 空中で上限を増やす。次の接地で反映される。
            motor.Settings.Jump.MaxJumps = 2;
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(2);
            Assert.That(motor.GetAbility<JumpAbility>().RemainingJumps, Is.EqualTo(2));
        }

        private sealed class DerivedLocomotionAbility : LocomotionAbility
        {
            public DerivedLocomotionAbility(LocomotionSettings settings)
                : base(settings) { }
        }

        [UnityTest]
        public IEnumerator Ability_DerivedLocomotion_KeepsJumpRouting()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var defaults = motor.GetAbility<LocomotionAbility>();
            Assert.That(motor.RemoveAbility(defaults), Is.True);
            var derived = new DerivedLocomotionAbility(motor.Settings.Locomotion);
            Assert.That(motor.AddAbility(derived), Is.True);
            Assert.That(motor.GetAbility<LocomotionAbility>(), Is.SameAs(derived));

            // 通常移動もジャンプの受け付けも、派生した所有者のままで効く。
            motor.Move(Vector2.up);
            yield return WaitSteps(10);
            Assert.That(motor.transform.position.z, Is.GreaterThan(0.2f));

            motor.Move(Vector2.zero);
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator ReaddedJumpAbility_MidAir_HasNoStalePendingOrBuffer()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.JumpBufferTime = 1f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.IsGrounded, Is.False);

            // 空中で押して先行入力を残し、その状態で付け直す。
            motor.Jump();
            var old = motor.GetAbility<JumpAbility>();
            Assert.That(motor.RemoveAbility(old), Is.True);
            motor.AddAbility(new JumpAbility(motor.Settings.Jump));

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            // 前の登録の先行入力は持ち越されず、着地しても跳ばない。
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator DisabledJumpAbility_TeleportWhileDisabled_CancelsPendingJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // 有効なうちに予約し、無効化してからテレポートする。予約の取り消しは
            // 無効かどうかに関わらず届くので、再有効化しても跳ばない。
            motor.Jump();
            var jump = motor.GetAbility<JumpAbility>();
            jump.IsEnabled = false;
            motor.Teleport(new Vector3(5f, 1f, 0f));
            jump.IsEnabled = true;
            yield return WaitSteps(5);

            Assert.That(motor.transform.position.x, Is.EqualTo(5f).Within(0.1f));
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
        }

        [UnityTest]
        public IEnumerator Coyote_LaunchDeparture_DoesNotExpireGroundJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.JumpBufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // Launch で離れる。歩いて落ちたわけではないのでコヨーテは仕掛からず、
            // 地上ジャンプの分は、窓より長く空中にいても失効しない。
            motor.Launch(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.GetAbility<JumpAbility>().RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator Coyote_ImpulseDeparture_DoesNotExpireGroundJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.JumpBufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // 上向きの力積で離れる。Launch と同じくジャンプ扱いの離脱なので、
            // 地上ジャンプの分は失効しない。
            motor.AddImpulse(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.GetAbility<JumpAbility>().RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator DisabledJumpAbility_LaunchWhileDisabled_CoyoteExpiresAfterEnable()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.JumpBufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            // 接地中に無効化してから Launch で離れる。引き離しの知らせは
            // 無効なアビリティへ届かない。
            var jump = motor.GetAbility<JumpAbility>();
            jump.IsEnabled = false;
            motor.Launch(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.False);

            // 空中で有効化したら、歩いて落ちたのと同じ扱いでコヨーテが数えられ、
            // 窓を過ぎれば地上ジャンプは失効する。
            jump.IsEnabled = true;
            yield return WaitSteps(20);
            Assert.That(jump.RemainingJumps, Is.EqualTo(0));

            motor.Jump();
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.LessThan(5f));
        }

        [UnityTest]
        public IEnumerator Ability_TeleportedHook_ReachesEnabledAndDisabled()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            var enabledProbe = new ProbeAbility();
            var disabledProbe = new ProbeAbility();
            motor.AddAbility(enabledProbe);
            motor.AddAbility(disabledProbe);
            disabledProbe.IsEnabled = false;

            // テレポートの知らせは、任意のアビリティへ、有効かどうかに関わらず届く。
            motor.Teleport(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(3);

            Assert.That(enabledProbe.TeleportedCount, Is.EqualTo(1));
            Assert.That(disabledProbe.TeleportedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Ability_ImpulseDepartureHook_ReachesEnabledOnly()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var enabledProbe = new ProbeAbility();
            var disabledProbe = new ProbeAbility();
            motor.AddAbility(enabledProbe);
            motor.AddAbility(disabledProbe);
            disabledProbe.IsEnabled = false;

            // 引き離しの知らせは、有効なアビリティへだけ届く（Launch の経路）。
            motor.Launch(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(3);
            Assert.That(enabledProbe.ImpulseDepartureCount, Is.EqualTo(1));
            Assert.That(disabledProbe.ImpulseDepartureCount, Is.EqualTo(0));

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(3);

            // 力積の経路でも同じ。
            motor.AddImpulse(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(3);
            Assert.That(enabledProbe.ImpulseDepartureCount, Is.EqualTo(2));
            Assert.That(disabledProbe.ImpulseDepartureCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Ability_ImpulseDepartureHook_SetVelocityDoesNotNotify()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            // SetVelocity はジャンプ扱いの差し替えではないので、知らせは届かない。
            motor.SetVelocity(new Vector3(0f, 5f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(probe.ImpulseDepartureCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Ability_TeleportedHook_RemovalDuringDispatch_SkipsRemoved()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            var remover = new RemovingProbeAbility();
            var victim = new ProbeAbility();
            var observer = new ProbeAbility();
            motor.AddAbility(remover);
            motor.AddAbility(victim);
            motor.AddAbility(observer);
            remover.ToRemove.Add(remover);
            remover.ToRemove.Add(victim);

            // 届ける相手は呼び出し時点の登録で固定される。配送の途中で
            // 外れた相手には届かず、後の相手には通常どおり届く。
            motor.Teleport(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(3);

            Assert.That(remover.TeleportedCount, Is.EqualTo(1));
            Assert.That(victim.TeleportedCount, Is.EqualTo(0));
            Assert.That(observer.TeleportedCount, Is.EqualTo(1));
            Assert.That(motor.Abilities.Contains(remover), Is.False);
            Assert.That(motor.Abilities.Contains(victim), Is.False);
        }
    }
}
