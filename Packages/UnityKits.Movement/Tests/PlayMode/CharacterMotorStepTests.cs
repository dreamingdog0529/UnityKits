using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorStepTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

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

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Step_ClimbsPointFourFive()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(1.5f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1.45f).Within(0.05f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Step_BlocksAboveOffset()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(1.5f, 0.3f, 0f), new Vector3(1f, 0.6f, 4f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.LessThan(0.8f));
            for (var settle = 0; settle < 40; settle++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator StepDown_SnapsDownSmallDrop()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            CreateBox(new Vector3(5f, -0.9f, 0f), new Vector3(10f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Move(Vector2.right);
            var stayedGrounded = true;
            for (var i = 0; i < 80; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded.CurrentValue)
                {
                    stayedGrounded = false;
                }
            }

            Assert.That(stayedGrounded, Is.True);
            Assert.That(motor.transform.position.x, Is.GreaterThan(2f));
            Assert.That(motor.transform.position.y, Is.EqualTo(0.6f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator StepDown_BecomesAirborneAboveOffset()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            CreateBox(new Vector3(5f, -1.1f, 0f), new Vector3(10f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Move(Vector2.right);
            var wentAirborne = false;
            var landed = false;
            for (var i = 0; i < 120; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded.CurrentValue)
                {
                    wentAirborne = true;
                }

                if (wentAirborne && motor.IsGrounded.CurrentValue)
                {
                    landed = true;
                    break;
                }
            }

            Assert.That(wentAirborne, Is.True);
            Assert.That(landed, Is.True);

            yield return WaitSteps(15);

            Assert.That(motor.transform.position.y, Is.EqualTo(0.4f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Step_NoTeleportWhileFalling()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            var motor = CreateMotor(new Vector3(0.3f, 2f, 0f));
            motor.Move(Vector2.right);

            var previousY = motor.transform.position.y;
            var maxStepRise = 0f;
            for (var i = 0; i < 90; i++)
            {
                yield return new WaitForFixedUpdate();
                var y = motor.transform.position.y;
                maxStepRise = Mathf.Max(maxStepRise, y - previousY);
                previousY = y;
            }

            Assert.That(maxStepRise, Is.LessThanOrEqualTo(0.1f));

            motor.Move(Vector2.zero);
            yield return WaitSteps(40);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
            var restY = motor.transform.position.y;
            Assert.That(restY, Is.EqualTo(1f).Within(0.06f).Or.EqualTo(1.44f).Within(0.06f));
        }

        [UnityTest]
        public IEnumerator Staircase_NarrowTreads_CrossesWithoutBackwardDrift()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            for (var i = 0; i < 7; i++)
            {
                CreateBox(new Vector3(0f, 0.1f + 0.2f * i, 0f), new Vector3(3.6f, 0.2f, 4.7f - 0.7f * i));
            }

            var flatMotor = CreateMotor(new Vector3(-7f, 1f, 7f));
            yield return WaitSteps(5);
            flatMotor.Move(new Vector2(0f, -1f));
            var flatSteps = 0;
            var flatCrossed = false;
            for (var i = 0; i < 300; i++)
            {
                yield return new WaitForFixedUpdate();
                flatSteps++;
                if (flatMotor.transform.position.z < -4f && flatMotor.IsGrounded.CurrentValue)
                {
                    flatCrossed = true;
                    break;
                }
            }

            flatMotor.Move(Vector2.zero);
            Assert.That(flatCrossed, Is.True, "平地を渡り切れなかった");

            var motor = CreateMotor(new Vector3(0f, 1f, 7f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Move(new Vector2(0f, -1f));
            var minZ = motor.transform.position.z;
            var maxBackwardDrift = 0f;
            var stairSteps = 0;
            var crossed = false;
            for (var i = 0; i < 300; i++)
            {
                yield return new WaitForFixedUpdate();
                stairSteps++;
                var z = motor.transform.position.z;
                minZ = Mathf.Min(minZ, z);
                maxBackwardDrift = Mathf.Max(maxBackwardDrift, z - minZ);
                if (z < -4f && motor.IsGrounded.CurrentValue)
                {
                    crossed = true;
                    break;
                }
            }

            Assert.That(crossed, Is.True, "階段を渡り切れなかった");
            Assert.That(maxBackwardDrift, Is.LessThanOrEqualTo(0.05f), "入力と逆方向への後退が発生した");
            Assert.That(stairSteps, Is.LessThanOrEqualTo(flatSteps * 1.5f + 10f), "階段の横断が平地に比べて遅すぎる");
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator StepDown_EscapesCornerOverlapOnNarrowTread()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            for (var i = 0; i < 7; i++)
            {
                CreateBox(new Vector3(0f, 0.1f + 0.2f * i, 0f), new Vector3(3.6f, 0.2f, 4.7f - 0.7f * i));
            }

            var motor = CreateMotor(new Vector3(0f, 2f, -0.8f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            var startZ = motor.transform.position.z;
            motor.Move(new Vector2(0f, -1f));
            var maxBackwardDrift = 0f;
            var escaped = false;
            for (var i = 0; i < 200; i++)
            {
                yield return new WaitForFixedUpdate();
                var z = motor.transform.position.z;
                maxBackwardDrift = Mathf.Max(maxBackwardDrift, z - startZ);
                if (z < -2.5f && motor.IsGrounded.CurrentValue)
                {
                    escaped = true;
                    break;
                }
            }

            Assert.That(escaped, Is.True, "角へのめり込みから抜け出せなかった");
            Assert.That(maxBackwardDrift, Is.LessThanOrEqualTo(0.05f), "入力と逆方向への後退が発生した");

            motor.Move(Vector2.zero);
            yield return WaitSteps(15);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator GroundGrace_SmallFallSpeedKeepsGrounded_LargeFallSpeedDoesNot()
        {
            var walkerFloor = CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 4f));
            var walker = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(walker.IsGrounded.CurrentValue, Is.True);
            Assert.That(walker.Ground.CurrentValue.Found, Is.True);

            Object.Destroy(walkerFloor);
            var graceRun = 0;
            var maxGraceRun = 0;
            var sawUngrounded = false;
            for (var i = 0; i < 60 && !sawUngrounded; i++)
            {
                yield return new WaitForFixedUpdate();
                if (walker.IsGrounded.CurrentValue && !walker.Ground.CurrentValue.Found)
                {
                    graceRun++;
                    if (graceRun > maxGraceRun)
                    {
                        maxGraceRun = graceRun;
                    }
                }
                else
                {
                    graceRun = 0;
                }

                if (!walker.IsGrounded.CurrentValue)
                {
                    sawUngrounded = true;
                }
            }

            Assert.That(maxGraceRun, Is.InRange(1, 2));
            Assert.That(sawUngrounded, Is.True);

            var diverFloor = CreateBox(new Vector3(10f, -0.5f, 0f), new Vector3(5f, 1f, 4f));
            var diver = CreateMotor(new Vector3(9f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(diver.IsGrounded.CurrentValue, Is.True);
            Assert.That(diver.Ground.CurrentValue.Found, Is.True);

            diver.SetVelocity(new Vector3(0f, -6f, 0f));
            Object.Destroy(diverFloor);
            var supportLost = false;
            var groundedWhenSupportLost = true;
            for (var i = 0; i < 30 && !supportLost; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!diver.Ground.CurrentValue.Found)
                {
                    supportLost = true;
                    groundedWhenSupportLost = diver.IsGrounded.CurrentValue;
                }
                else
                {
                    diver.SetVelocity(new Vector3(0f, -6f, 0f));
                }
            }

            Assert.That(supportLost, Is.True);
            Assert.That(groundedWhenSupportLost, Is.False);
        }
    }
}
