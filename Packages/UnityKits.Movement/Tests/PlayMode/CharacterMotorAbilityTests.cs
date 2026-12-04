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

        private sealed class ProbeAbility : MovementAbility
        {
            public int AttachCount;
            public int DetachCount;
            public int EnabledCount;
            public int DisabledCount;
            public int BeforeStepCount;
            public int AfterStepCount;
            public int TeleportedCount;
            public readonly List<bool> GroundedChanges = new List<bool>();
            public readonly List<bool> BeforeStepOverride = new List<bool>();
            public readonly List<bool> AfterStepOverride = new List<bool>();
            public readonly List<bool> AfterStepGrounded = new List<bool>();
            public readonly List<MovementAbility> AfterStepOwner = new List<MovementAbility>();

            public override void OnAttached()
            {
                AttachCount++;
            }

            public override void OnDetached()
            {
                DetachCount++;
            }

            protected override void OnEnabled()
            {
                EnabledCount++;
            }

            protected override void OnDisabled()
            {
                DisabledCount++;
            }

            public override void OnBeforeStep(in AbilityContext context)
            {
                BeforeStepCount++;
                BeforeStepOverride.Add(context.HasVelocityOverride);
            }

            public override void OnGroundedChanged(bool isGrounded)
            {
                GroundedChanges.Add(isGrounded);
            }

            public override void OnTeleported()
            {
                TeleportedCount++;
            }

            public override void OnAfterStep(in AbilityContext context)
            {
                AfterStepCount++;
                AfterStepOverride.Add(context.HasVelocityOverride);
                AfterStepGrounded.Add(context.IsGrounded);
                AfterStepOwner.Add(context.VelocityOwner);
            }
        }

        private sealed class OtherAbility : MovementAbility { }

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

        private sealed class ConstantVelocityAbility : MovementAbility
        {
            private readonly int _priority;
            private readonly Vector3 _velocity;

            public ConstantVelocityAbility(int priority, Vector3 velocity)
            {
                _priority = priority;
                _velocity = velocity;
            }

            public override int? VelocityPriority => _priority;

            public override Vector3 ComputeVelocity(in AbilityContext context)
            {
                return _velocity;
            }
        }

        private sealed class BeforeStepClaimAbility : MovementAbility
        {
            private bool _shouldClaim;
            public bool ArmOnNextStep;
            public int ComputeCount;

            public override int? VelocityPriority => _shouldClaim ? 10 : null;

            public override void OnBeforeStep(in AbilityContext context)
            {
                if (ArmOnNextStep)
                {
                    _shouldClaim = true;
                    ArmOnNextStep = false;
                }
            }

            public override Vector3 ComputeVelocity(in AbilityContext context)
            {
                ComputeCount++;
                return new Vector3(4f, 0f, 0f);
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

        private CharacterMotor CreateConfiguredMotor(Vector3 position, Action<MotorSettings> configure)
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

            Assert.That(motor.Abilities.Count, Is.EqualTo(0));

            var probe = new ProbeAbility();
            Assert.Throws<ArgumentNullException>(() => motor.AddAbility(null));

            Assert.That(motor.AddAbility(probe), Is.True);
            Assert.That(probe.AttachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.SameAs(motor));
            Assert.That(motor.GetAbility<ProbeAbility>(), Is.SameAs(probe));
            Assert.That(motor.TryGetAbility<ProbeAbility>(out var found), Is.True);
            Assert.That(found, Is.SameAs(probe));

            Assert.That(motor.AddAbility(probe), Is.False);
            Assert.That(probe.AttachCount, Is.EqualTo(1));

            probe.IsEnabled = false;
            Assert.That(probe.DisabledCount, Is.EqualTo(1));
            probe.IsEnabled = true;
            Assert.That(probe.EnabledCount, Is.EqualTo(1));

            Assert.That(motor.RemoveAbility(probe), Is.True);
            Assert.That(probe.DetachCount, Is.EqualTo(1));
            Assert.That(probe.Motor, Is.Null);
            Assert.That(motor.GetAbility<ProbeAbility>(), Is.Null);
            Assert.That(motor.TryGetAbility<ProbeAbility>(out _), Is.False);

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
            Assert.That(motor.TryGetAbility<OtherAbility>(out _), Is.False);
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
            Assert.That(probe.BeforeStepCount, Is.GreaterThan(0));
            Assert.That(probe.AfterStepCount, Is.GreaterThan(0));
            Assert.That(motor.Abilities.Count, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Ability_OnBeforeStep_RunsBeforeVelocityOwnershipResolution()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            var ability = new BeforeStepClaimAbility();
            motor.AddAbility(ability);
            yield return WaitSteps(2);
            Assert.That(ability.ComputeCount, Is.EqualTo(0));

            ability.ArmOnNextStep = true;
            yield return new WaitForFixedUpdate();

            Assert.That(ability.ComputeCount, Is.EqualTo(1));
            Assert.That(motor.Velocity.x, Is.EqualTo(4f).Within(0.1f));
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

            var probe = new ProbeAbility { IsEnabled = false };
            motor.AddAbility(probe);

            yield return WaitSteps(10);
            Assert.That(probe.BeforeStepCount, Is.EqualTo(0));
            Assert.That(probe.AfterStepCount, Is.EqualTo(0));

            probe.IsEnabled = true;
            yield return WaitSteps(10);
            Assert.That(probe.BeforeStepCount, Is.GreaterThan(0));
            Assert.That(probe.AfterStepCount, Is.GreaterThan(0));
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
        public IEnumerator Jump_MaxJumpsZero_DisablesJumping()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 0;
            });
            var control = CreateMotor(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(control.IsGrounded, Is.True);

            motor.Jump();
            control.Jump();
            yield return WaitSteps(2);

            Assert.That(control.Velocity.y, Is.GreaterThan(3f));
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
            Assert.That(motor.RemainingJumps, Is.EqualTo(0));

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
        public IEnumerator Ability_OverrideFlag_ReachesAfterStep()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var probe = new ProbeAbility();
            motor.AddAbility(probe);

            motor.SetVelocity(new Vector3(0f, 3f, 0f));
            yield return WaitSteps(1);

            Assert.That(probe.BeforeStepOverride.Count, Is.EqualTo(1));
            Assert.That(probe.BeforeStepOverride[0], Is.False);
            Assert.That(probe.AfterStepOverride[0], Is.True);
            Assert.That(probe.AfterStepOwner[0], Is.Null);
        }

        [UnityTest]
        public IEnumerator Ability_AfterStep_SeesPostStepGrounded()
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
            Assert.That(probe.AfterStepGrounded[probe.AfterStepGrounded.Count - 1], Is.True);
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

            Assert.That(motorA.RemoveAbility(probe), Is.True);
            Assert.That(motorB.AddAbility(probe), Is.True);
            Assert.That(probe.Motor, Is.SameAs(motorB));
        }

        [UnityTest]
        public IEnumerator Jump_MaxJumpsEdit_AppliesFromNextGrounding()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
            });
            yield return WaitSteps(3);
            Assert.That(motor.RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.IsGrounded, Is.False);

            motor.Settings.Jump.MaxJumps = 2;
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(2);
            Assert.That(motor.RemainingJumps, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator Coyote_UpwardSetVelocity_DoesNotExpireGroundJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateConfiguredMotor(new Vector3(0f, 1f, 0f), settings =>
            {
                settings.Jump.MaxJumps = 1;
                settings.Jump.CoyoteTime = 0.15f;
                settings.Jump.BufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetVelocity(new Vector3(0f, 8f, 0f));
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.RemainingJumps, Is.EqualTo(1));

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
                settings.Jump.BufferTime = 0f;
            });
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.AddForce(new Vector3(0f, 8f, 0f), ForceMode.Impulse);
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.RemainingJumps, Is.EqualTo(1));

            motor.Jump();
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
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

            motor.Teleport(new Vector3(5f, 1f, 0f));
            yield return WaitSteps(3);

            Assert.That(enabledProbe.TeleportedCount, Is.EqualTo(1));
            Assert.That(disabledProbe.TeleportedCount, Is.EqualTo(1));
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
