using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorAbilityModeTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        // 入力方向へ 2 m/s で進み、重力を無視してその場の高さを保つアビリティ。
        private sealed class HoverAbility : MovementAbility
        {
            public int AttachCount;
            public int DetachCount;
            public CharacterMotor AttachedMotor;

            public override void OnAttach()
            {
                AttachCount++;
                AttachedMotor = Motor;
            }

            public override void OnDetach()
            {
                DetachCount++;
            }

            public override bool WantsVelocityOwnership => true;

            public override AbilityVelocity ComputeVelocity(in AbilityStep step)
            {
                var velocity = step.DesiredDirection * 2f;
                return new AbilityVelocity(new Vector3(velocity.x, 0f, velocity.z), false);
            }
        }

        // 今の速度をそのまま返すアビリティ。外力や重力の扱いを見るために使う。
        private sealed class PassThroughAbility : MovementAbility
        {
            public override bool WantsVelocityOwnership => true;

            public override AbilityVelocity ComputeVelocity(in AbilityStep step)
            {
                return new AbilityVelocity(step.CurrentVelocity, false);
            }
        }

        // 重力だけを自分で積むアビリティ。水平方向は止め、落下と着地は通常どおり進む。
        private sealed class GravityAbility : MovementAbility
        {
            public override bool WantsVelocityOwnership => true;

            public override AbilityVelocity ComputeVelocity(in AbilityStep step)
            {
                var fall = MotorMath.StepFallSpeed(
                    step.CurrentVelocity.y,
                    step.Settings.Gravity,
                    step.Settings.MaxFallSpeed,
                    step.DeltaTime
                );
                return new AbilityVelocity(new Vector3(0f, fall, 0f), false);
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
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
        public IEnumerator Ability_HoverIgnoresGravity()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            motor.AddAbility(new HoverAbility());

            yield return WaitSteps(30);
            Assert.That(motor.transform.position.y, Is.EqualTo(3f).Within(0.05f));

            motor.Move(Vector2.up);
            yield return WaitSteps(50);
            Assert.That(motor.transform.position.z, Is.GreaterThan(1f));
            Assert.That(motor.transform.position.y, Is.EqualTo(3f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Ability_SwitchBackRestoresGravity()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            var hover = new HoverAbility();
            motor.AddAbility(hover);
            yield return WaitSteps(10);
            Assert.That(motor.transform.position.y, Is.EqualTo(3f).Within(0.05f));

            motor.RemoveAbility(hover);
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Ability_AttachDetachCallbacks()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            var a = new HoverAbility();
            var b = new HoverAbility();

            motor.AddAbility(a);
            Assert.That(a.AttachCount, Is.EqualTo(1));
            Assert.That(a.AttachedMotor, Is.SameAs(motor));
            Assert.That(motor.GetAbility<HoverAbility>(), Is.SameAs(a));

            // アビリティは共存する。2つ目を付けても1つ目は外れない。
            motor.AddAbility(b);
            Assert.That(a.DetachCount, Is.EqualTo(0));
            Assert.That(b.AttachCount, Is.EqualTo(1));
            Assert.That(motor.GetAbility<HoverAbility>(), Is.SameAs(a));

            motor.RemoveAbility(a);
            Assert.That(a.DetachCount, Is.EqualTo(1));
            Assert.That(motor.GetAbility<HoverAbility>(), Is.SameAs(b));

            motor.RemoveAbility(b);
            Assert.That(b.DetachCount, Is.EqualTo(1));
            Assert.That(motor.GetAbility<HoverAbility>(), Is.Null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Ability_JumpIsNoOpWhileOwned()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.AddAbility(new HoverAbility());
            motor.Jump();
            yield return WaitSteps(5);

            Assert.That(motor.Velocity.y, Is.EqualTo(0f).Within(0.01f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Ability_UpwardImpulse_UngroundsImmediately()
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

            // 接地中の上向きの力積は、通常移動と同じくそのステップで接地を外し、
            // ジャンプで離れた扱いになる（コヨーテは仕掛からない）。
            var passThrough = new PassThroughAbility();
            motor.AddAbility(passThrough);
            motor.AddImpulse(new Vector3(0f, 6f, 0f));
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
            Assert.That(motor.IsGrounded, Is.False);

            motor.RemoveAbility(passThrough);
            yield return WaitSteps(15);
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator Ability_JumpBufferDoesNotFireWhileOwned()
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

            // 空中で押した分は先行入力として残る。別の所有者がいる間に着地しても、
            // その間は発火しない。
            motor.Jump();
            var gravity = new GravityAbility();
            motor.AddAbility(gravity);
            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True);
            yield return WaitSteps(10);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.Velocity.y, Is.LessThan(1f));

            // 所有者が通常移動へ戻ったら、止まっていた先行入力が再開して跳ぶ。
            // 発火は戻った直後のステップの終わりなので、跳躍はその次のステップ。
            motor.RemoveAbility(gravity);
            yield return WaitSteps(1);
            Assert.That(motor.Velocity.y, Is.LessThan(1f));
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator Ability_CoyoteDoesNotExpireWhileOwned()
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

            // 床の端から歩いて落ちる。離れたらすぐ別の所有者を入れ、
            // コヨーテの猶予（0.15秒）を超えて空中で過ごす。
            motor.Move(Vector2.up);
            for (var i = 0; i < 200 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.False);
            var gravity = new GravityAbility();
            motor.AddAbility(gravity);
            yield return WaitSteps(20);

            // 所有者が担っている間はコヨーテの残り時間を数えないので、戻ってからでも跳べる。
            motor.RemoveAbility(gravity);
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator Ability_JumpPressWhileOwned_IsDiscarded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var hover = new HoverAbility();
            motor.AddAbility(hover);
            motor.Jump();
            yield return WaitSteps(5);

            // 押下は捨てられ、ジャンプ回数も消費されていない。
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.GetAbility<JumpAbility>().RemainingJumps, Is.EqualTo(2));

            motor.RemoveAbility(hover);
            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }

        [UnityTest]
        public IEnumerator Ability_JumpPressAfterOwnerRemoved_Fires()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var hover = new HoverAbility();
            motor.AddAbility(hover);
            motor.RemoveAbility(hover);

            motor.Jump();
            yield return WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(3f));
        }
    }
}
