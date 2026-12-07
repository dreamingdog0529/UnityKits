using System.Collections;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    internal readonly struct StepCourseResult
    {
        public StepCourseResult(
            bool reachedGoal,
            bool snagged,
            bool fellOut,
            bool timedOut,
            CourseSection section,
            Vector3 finalPosition,
            Vector3 finalVelocity,
            bool finalGrounded,
            float maxForwardX,
            float elapsedSeconds,
            float stalledSeconds,
            float maxStallSeconds,
            CourseSection maxStallSection,
            int ungroundedCount
        )
        {
            ReachedGoal = reachedGoal;
            Snagged = snagged;
            FellOut = fellOut;
            TimedOut = timedOut;
            Section = section;
            FinalPosition = finalPosition;
            FinalVelocity = finalVelocity;
            FinalGrounded = finalGrounded;
            MaxForwardX = maxForwardX;
            ElapsedSeconds = elapsedSeconds;
            StalledSeconds = stalledSeconds;
            MaxStallSeconds = maxStallSeconds;
            MaxStallSection = maxStallSection;
            UngroundedCount = ungroundedCount;
        }

        public bool ReachedGoal { get; }

        public bool Snagged { get; }

        public bool FellOut { get; }

        public bool TimedOut { get; }

        public CourseSection Section { get; }

        public Vector3 FinalPosition { get; }

        public Vector3 FinalVelocity { get; }

        public bool FinalGrounded { get; }

        public float MaxForwardX { get; }

        public float ElapsedSeconds { get; }

        public float StalledSeconds { get; }

        public float MaxStallSeconds { get; }

        public CourseSection MaxStallSection { get; }

        public int UngroundedCount { get; }

        public string FormatFailureMessage(string courseName, float goalX)
        {
            var reason =
                Snagged ? "引っ掛かりを検出（入力継続中に前進停止）"
                : FellOut ? "コース外へ落下"
                : TimedOut ? "制限時間内にゴール未到達"
                : "ゴール未到達";
            return $"[{courseName}] {reason}: 区間='{Section.Name}' (x={Section.StartX:F2}..{Section.EndX:F2}), "
                + $"位置=({FinalPosition.x:F3}, {FinalPosition.y:F3}, {FinalPosition.z:F3}), "
                + $"到達maxX={MaxForwardX:F3}/{goalX:F2}, 停滞時間={StalledSeconds:F2}s (最大停滞={MaxStallSeconds:F2}s @ '{MaxStallSection.Name}'), "
                + $"経過={ElapsedSeconds:F2}s, grounded={FinalGrounded}, vel=({FinalVelocity.x:F2}, {FinalVelocity.y:F2}, {FinalVelocity.z:F2})";
        }
    }

    internal static class StepCourseRunner
    {
        public const float DefaultMinForwardAdvance = 0.01f;
        public const float DefaultStallThresholdSeconds = 0.30f;
        private const float FallOutY = -10f;
        private const int SettleSteps = 5;

        public static IEnumerator Run(
            StepCourseBuilder builder,
            CharacterMotor motor,
            float goalX,
            System.Action<StepCourseResult> onCompleted,
            float inputMagnitude = 1f,
            float stallThresholdSeconds = DefaultStallThresholdSeconds,
            float minForwardAdvance = DefaultMinForwardAdvance,
            float maxDurationSeconds = 0f,
            float lateralInput = 0f
        )
        {
            for (var i = 0; i < SettleSteps; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True, "開始前に接地できなかった");

            var ungroundedCount = 0;
            void OnGroundedChanged(bool grounded)
            {
                if (!grounded)
                {
                    ungroundedCount++;
                }
            }

            motor.GroundedChanged += OnGroundedChanged;

            var startX = motor.Position.x;
            var courseDistance = Mathf.Max(1f, goalX - startX);
            var expectedSpeed = Mathf.Max(
                0.5f,
                motor.Settings.Locomotion.MaxSpeed * Mathf.Clamp01(inputMagnitude) * 0.3f
            );
            var timeoutSeconds = maxDurationSeconds > 0f ? maxDurationSeconds : courseDistance / expectedSpeed + 5f;
            var maxForwardX = startX;
            var elapsed = 0f;
            var stalled = 0f;
            var maxStall = 0f;
            var maxStallSection = builder.FindSectionAt(startX);

            var reachedGoal = false;
            var snagged = false;
            var fellOut = false;
            var timedOut = false;

            var moveInput = new Vector2(Mathf.Clamp01(inputMagnitude), lateralInput);
            if (moveInput.sqrMagnitude > 1f)
            {
                moveInput = moveInput.normalized * Mathf.Clamp01(inputMagnitude);
            }

            motor.Move(moveInput);

            try
            {
                while (elapsed < timeoutSeconds)
                {
                    yield return new WaitForFixedUpdate();

                    var dt = Time.fixedDeltaTime;
                    elapsed += dt;
                    var pos = motor.Position;

                    if (pos.y < FallOutY)
                    {
                        fellOut = true;
                        break;
                    }

                    if (pos.x >= goalX)
                    {
                        reachedGoal = true;
                        maxForwardX = Mathf.Max(maxForwardX, pos.x);
                        break;
                    }

                    if (pos.x >= maxForwardX + minForwardAdvance)
                    {
                        maxForwardX = pos.x;
                        stalled = 0f;
                    }
                    else
                    {
                        stalled += dt;
                        if (stalled > maxStall)
                        {
                            maxStall = stalled;
                            maxStallSection = builder.FindSectionAt(pos.x + motor.Settings.Radius + 0.05f);
                        }

                        if (stalled >= stallThresholdSeconds)
                        {
                            snagged = true;
                            break;
                        }
                    }
                }

                if (!reachedGoal && !snagged && !fellOut)
                {
                    timedOut = true;
                }
            }
            finally
            {
                motor.Move(Vector2.zero);
                motor.GroundedChanged -= OnGroundedChanged;
            }

            var finalPos = motor.Position;
            var sectionProbeX = snagged ? finalPos.x + motor.Settings.Radius + 0.05f : finalPos.x;
            var finalSection = builder.FindSectionAt(sectionProbeX);
            onCompleted(
                new StepCourseResult(
                    reachedGoal,
                    snagged,
                    fellOut,
                    timedOut,
                    finalSection,
                    finalPos,
                    motor.Velocity,
                    motor.IsGrounded,
                    maxForwardX,
                    elapsed,
                    stalled,
                    maxStall,
                    maxStallSection,
                    ungroundedCount
                )
            );
        }
    }
}
