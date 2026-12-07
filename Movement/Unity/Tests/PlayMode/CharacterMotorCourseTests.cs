using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorCourseTests
    {
        private const float StartRunwayLength = 3f;
        private const float MotorStartX = -1.5f;
        private const float GoalMargin = 0.5f;
        private const float SpeedParityToleranceRatio = 0.05f;
        private const int SettleSteps = 5;

        private StepCourseBuilder _builder;

        [TearDown]
        public void TearDown()
        {
            _builder?.Dispose();
            _builder = null;
        }

        private StepCourseBuilder CreateCourse(float startY = 0f)
        {
            _builder = new StepCourseBuilder(-StartRunwayLength, startY);
            _builder.AddFlat("StartRunway", StartRunwayLength);
            return _builder;
        }

        private IEnumerator RunAndAssertCourse(
            string courseName,
            float startY = 0f,
            float inputMagnitude = 1f,
            float z = 0f,
            bool requireContinuousGrounding = false
        )
        {
            var goalX = _builder.CursorX - GoalMargin;
            var motor = _builder.CreateMotor(MotorStartX, startY + 1f, z);
            StepCourseResult result = default;

            yield return StepCourseRunner.Run(_builder, motor, goalX, r => result = r, inputMagnitude);

            TestContext.Out.WriteLine(
                $"[{courseName}] reached={result.ReachedGoal}, snagged={result.Snagged}, "
                    + $"elapsed={result.ElapsedSeconds:F2}s, maxX={result.MaxForwardX:F2}/{goalX:F2}, "
                    + $"maxStall={result.MaxStallSeconds:F2}s @ '{result.MaxStallSection.Name}', "
                    + $"ungrounded={result.UngroundedCount}, finalSection='{result.Section.Name}', "
                    + $"finalPos=({result.FinalPosition.x:F3}, {result.FinalPosition.y:F3}, {result.FinalPosition.z:F3})"
            );

            Assert.That(result.Snagged, Is.False, result.FormatFailureMessage(courseName, goalX));
            Assert.That(result.FellOut, Is.False, result.FormatFailureMessage(courseName, goalX));
            Assert.That(result.TimedOut, Is.False, result.FormatFailureMessage(courseName, goalX));
            Assert.That(result.ReachedGoal, Is.True, result.FormatFailureMessage(courseName, goalX));
            if (requireContinuousGrounding)
            {
                Assert.That(
                    result.UngroundedCount,
                    Is.EqualTo(0),
                    $"[{courseName}] 走行中に意図しない離地が発生した (ungrounded={result.UngroundedCount})"
                );
            }
        }

        private IEnumerator RunFlatReference(
            float totalSurfaceDistance,
            System.Action<StepCourseResult, float> onCompleted
        )
        {
            var flatCourse = CreateCourse();
            var runwayAfterStart = StartRunwayLength + MotorStartX;
            var remainingFlat = totalSurfaceDistance - runwayAfterStart + GoalMargin;
            flatCourse.AddFlat("SpeedParity_Flat", remainingFlat);
            var flatGoalX = flatCourse.CursorX - GoalMargin;
            StepCourseResult flatResult = default;

            yield return StepCourseRunner.Run(flatCourse, flatCourse.CreateMotor(MotorStartX, 1f), flatGoalX, r =>
                flatResult = r
            );

            _builder?.Dispose();
            _builder = null;

            onCompleted(flatResult, flatGoalX);
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
                yield return null;
            }
        }

        // ---------------------------------------------------------------------
        // 1. 斜面の登りと下り（速度と安定性の確認）
        // ---------------------------------------------------------------------

        [UnityTest]
        public IEnumerator Slopes_GentleToSteepUpAndDown_WalksThroughWithoutSnagAndStaysGrounded()
        {
            var course = CreateCourse();
            course
                .AddSlopeUp("SlopeUp_15deg", 15f, 3.0f, 1.5f)
                .AddSlopeDown("SlopeDown_15deg", 15f, 3.0f, 1.5f)
                .AddSlopeUp("SlopeUp_25deg", 25f, 3.0f, 1.5f)
                .AddSlopeDown("SlopeDown_25deg", 25f, 3.0f, 1.5f)
                .AddSlopeUp("SlopeUp_35deg", 35f, 3.0f, 1.5f)
                .AddSlopeDown("SlopeDown_35deg", 35f, 3.0f, 1.5f)
                .AddSlopeUp("SlopeUp_42deg", 42f, 2.5f, 1.5f)
                .AddSlopeDown("SlopeDown_42deg", 42f, 2.5f, 2.0f);

            yield return RunAndAssertCourse("Slopes_GentleToSteepUpAndDown", requireContinuousGrounding: true);
        }

        [UnityTest]
        public IEnumerator Slopes_Uphill_MaintainsSurfaceSpeedParityWithFlatGround()
        {
            const float AngleDegrees = 30f;
            const float RunLength = 6.0f;
            const float TailFlat = 2.0f;

            var runwayAfterStart = StartRunwayLength + MotorStartX;
            var slopeSurfaceLength = RunLength / Mathf.Cos(AngleDegrees * Mathf.Deg2Rad);
            var totalSurfaceDistance = runwayAfterStart + slopeSurfaceLength + (TailFlat - GoalMargin);

            StepCourseResult flatResult = default;
            var flatGoalX = 0f;
            yield return RunFlatReference(totalSurfaceDistance, (r, gx) =>
            {
                flatResult = r;
                flatGoalX = gx;
            });

            var slopeCourse = CreateCourse();
            slopeCourse.AddSlopeUp("SpeedParity_SlopeUp_30deg", AngleDegrees, RunLength, TailFlat);
            var slopeGoalX = slopeCourse.CursorX - GoalMargin;
            StepCourseResult slopeResult = default;

            yield return StepCourseRunner.Run(slopeCourse, slopeCourse.CreateMotor(MotorStartX, 1f), slopeGoalX, r =>
                slopeResult = r
            );

            Assert.That(flatResult.ReachedGoal, Is.True, flatResult.FormatFailureMessage("SlopeUp_FlatRef", flatGoalX));
            Assert.That(slopeResult.Snagged, Is.False, slopeResult.FormatFailureMessage("SlopeUp_30deg", slopeGoalX));
            Assert.That(slopeResult.FellOut, Is.False, slopeResult.FormatFailureMessage("SlopeUp_30deg", slopeGoalX));
            Assert.That(
                slopeResult.ReachedGoal,
                Is.True,
                slopeResult.FormatFailureMessage("SlopeUp_30deg", slopeGoalX)
            );
            Assert.That(
                slopeResult.UngroundedCount,
                Is.EqualTo(0),
                $"登り斜面で意図しない離地が発生した (ungrounded={slopeResult.UngroundedCount})"
            );

            var flatSpeed = totalSurfaceDistance / flatResult.ElapsedSeconds;
            var slopeSpeed = totalSurfaceDistance / slopeResult.ElapsedSeconds;

            TestContext.Out.WriteLine(
                $"[SlopeUp_SpeedParity] surfaceDist={totalSurfaceDistance:F2}m, flat: elapsed={flatResult.ElapsedSeconds:F2}s, avgSpeed={flatSpeed:F3}m/s, slopeUp: elapsed={slopeResult.ElapsedSeconds:F2}s, avgSpeed={slopeSpeed:F3}m/s, ungrounded={slopeResult.UngroundedCount}"
            );

            Assert.That(
                slopeSpeed,
                Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio),
                $"登り斜面(30°)の斜面沿い平均速度 {slopeSpeed:F3}m/s が平面 {flatSpeed:F3}m/s と一致しない。経過時間は平面 {flatResult.ElapsedSeconds:F2}s、斜面 {slopeResult.ElapsedSeconds:F2}s"
            );
        }

        [UnityTest]
        public IEnumerator Slopes_Downhill_MaintainsSurfaceSpeedParityWithFlatGround()
        {
            const float StartY = 5.0f;
            const float AngleDegrees = 30f;
            const float RunLength = 6.0f;
            const float TailFlat = 2.0f;

            var runwayAfterStart = StartRunwayLength + MotorStartX;
            var slopeSurfaceLength = RunLength / Mathf.Cos(AngleDegrees * Mathf.Deg2Rad);
            var totalSurfaceDistance = runwayAfterStart + slopeSurfaceLength + (TailFlat - GoalMargin);

            StepCourseResult flatResult = default;
            var flatGoalX = 0f;
            yield return RunFlatReference(totalSurfaceDistance, (r, gx) =>
            {
                flatResult = r;
                flatGoalX = gx;
            });

            var slopeCourse = CreateCourse(StartY);
            slopeCourse.AddSlopeDown("SpeedParity_SlopeDown_30deg", AngleDegrees, RunLength, TailFlat);
            var slopeGoalX = slopeCourse.CursorX - GoalMargin;
            StepCourseResult slopeResult = default;

            yield return StepCourseRunner.Run(
                slopeCourse,
                slopeCourse.CreateMotor(MotorStartX, StartY + 1f),
                slopeGoalX,
                r => slopeResult = r
            );

            Assert.That(
                flatResult.ReachedGoal,
                Is.True,
                flatResult.FormatFailureMessage("SlopeDown_FlatRef", flatGoalX)
            );
            Assert.That(slopeResult.Snagged, Is.False, slopeResult.FormatFailureMessage("SlopeDown_30deg", slopeGoalX));
            Assert.That(slopeResult.FellOut, Is.False, slopeResult.FormatFailureMessage("SlopeDown_30deg", slopeGoalX));
            Assert.That(
                slopeResult.ReachedGoal,
                Is.True,
                slopeResult.FormatFailureMessage("SlopeDown_30deg", slopeGoalX)
            );
            Assert.That(
                slopeResult.UngroundedCount,
                Is.EqualTo(0),
                $"下り斜面で意図しない離地が発生した (ungrounded={slopeResult.UngroundedCount})"
            );

            var flatSpeed = totalSurfaceDistance / flatResult.ElapsedSeconds;
            var slopeSpeed = totalSurfaceDistance / slopeResult.ElapsedSeconds;

            TestContext.Out.WriteLine(
                $"[SlopeDown_SpeedParity] surfaceDist={totalSurfaceDistance:F2}m, flat: elapsed={flatResult.ElapsedSeconds:F2}s, avgSpeed={flatSpeed:F3}m/s, slopeDown: elapsed={slopeResult.ElapsedSeconds:F2}s, avgSpeed={slopeSpeed:F3}m/s, ungrounded={slopeResult.UngroundedCount}"
            );

            Assert.That(
                slopeSpeed,
                Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio),
                $"下り斜面(30°)の斜面沿い平均速度 {slopeSpeed:F3}m/s が平面 {flatSpeed:F3}m/s と一致しない。経過時間は平面 {flatResult.ElapsedSeconds:F2}s、斜面 {slopeResult.ElapsedSeconds:F2}s"
            );
        }

        [UnityTest]
        public IEnumerator Slopes_UpAndDownCombined_MaintainsSurfaceSpeedParityWithFlatGround()
        {
            const float Angle1 = 20f;
            const float Run1 = 4.0f;
            const float Angle2 = 35f;
            const float Run2 = 3.5f;
            const float Landing = 1.5f;
            const float TailFlat = 2.0f;

            var runwayAfterStart = StartRunwayLength + MotorStartX;
            var totalSurfaceDistance =
                runwayAfterStart
                + Run1 / Mathf.Cos(Angle1 * Mathf.Deg2Rad)
                + Landing
                + Run1 / Mathf.Cos(Angle1 * Mathf.Deg2Rad)
                + Landing
                + Run2 / Mathf.Cos(Angle2 * Mathf.Deg2Rad)
                + Landing
                + Run2 / Mathf.Cos(Angle2 * Mathf.Deg2Rad)
                + (TailFlat - GoalMargin);

            StepCourseResult flatResult = default;
            var flatGoalX = 0f;
            yield return RunFlatReference(totalSurfaceDistance, (r, gx) =>
            {
                flatResult = r;
                flatGoalX = gx;
            });

            var slopeCourse = CreateCourse();
            slopeCourse
                .AddSlopeUp("Combined_SlopeUp_20deg", Angle1, Run1, Landing)
                .AddSlopeDown("Combined_SlopeDown_20deg", Angle1, Run1, Landing)
                .AddSlopeUp("Combined_SlopeUp_35deg", Angle2, Run2, Landing)
                .AddSlopeDown("Combined_SlopeDown_35deg", Angle2, Run2, TailFlat);
            var slopeGoalX = slopeCourse.CursorX - GoalMargin;
            StepCourseResult slopeResult = default;

            yield return StepCourseRunner.Run(slopeCourse, slopeCourse.CreateMotor(MotorStartX, 1f), slopeGoalX, r =>
                slopeResult = r
            );

            Assert.That(
                flatResult.ReachedGoal,
                Is.True,
                flatResult.FormatFailureMessage("SlopeCombined_FlatRef", flatGoalX)
            );
            Assert.That(slopeResult.Snagged, Is.False, slopeResult.FormatFailureMessage("SlopeCombined", slopeGoalX));
            Assert.That(slopeResult.FellOut, Is.False, slopeResult.FormatFailureMessage("SlopeCombined", slopeGoalX));
            Assert.That(
                slopeResult.ReachedGoal,
                Is.True,
                slopeResult.FormatFailureMessage("SlopeCombined", slopeGoalX)
            );
            Assert.That(
                slopeResult.UngroundedCount,
                Is.EqualTo(0),
                $"複合斜面コースで意図しない離地が発生した (ungrounded={slopeResult.UngroundedCount})"
            );

            var flatSpeed = totalSurfaceDistance / flatResult.ElapsedSeconds;
            var slopeSpeed = totalSurfaceDistance / slopeResult.ElapsedSeconds;

            TestContext.Out.WriteLine(
                $"[SlopeCombined_SpeedParity] surfaceDist={totalSurfaceDistance:F2}m, flat: elapsed={flatResult.ElapsedSeconds:F2}s, avgSpeed={flatSpeed:F3}m/s, combined: elapsed={slopeResult.ElapsedSeconds:F2}s, avgSpeed={slopeSpeed:F3}m/s, ungrounded={slopeResult.UngroundedCount}"
            );

            Assert.That(
                slopeSpeed,
                Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio),
                $"複合斜面コースの斜面沿い平均速度 {slopeSpeed:F3}m/s が平面 {flatSpeed:F3}m/s と一致しない。経過時間は平面 {flatResult.ElapsedSeconds:F2}s、斜面 {slopeResult.ElapsedSeconds:F2}s"
            );
        }

        [UnityTest]
        public IEnumerator Slopes_SlowWalk_UpAndDown_WalksThroughStably()
        {
            var course = CreateCourse();
            course
                .AddSlopeUp("SlowSlopeUp_20deg", 20f, 3.0f, 1.0f)
                .AddSlopeDown("SlowSlopeDown_20deg", 20f, 3.0f, 1.0f)
                .AddSlopeUp("SlowSlopeUp_35deg", 35f, 2.5f, 1.0f)
                .AddSlopeDown("SlowSlopeDown_35deg", 35f, 2.5f, 1.5f);

            yield return RunAndAssertCourse(
                "Slopes_SlowWalk_UpAndDown",
                inputMagnitude: 0.3f,
                requireContinuousGrounding: true
            );
        }

        // ---------------------------------------------------------------------
        // 2. 球面歩行（曲面の上を歩く動きの確認）
        // ---------------------------------------------------------------------

        [UnityTest]
        public IEnumerator SphereSurface_WalkOverDomes_WalksThroughWithoutSnagAndStaysGrounded()
        {
            var course = CreateCourse();
            course
                .AddSphereDome("SphereDome_R8_30deg", 8f, 30f, 2.0f)
                .AddSphereDome("SphereDome_R5_35deg", 5f, 35f, 2.0f);

            yield return RunAndAssertCourse("SphereSurface_WalkOverDomes", requireContinuousGrounding: true);
        }

        [UnityTest]
        public IEnumerator SphereSurface_WalkOffCenterOverDome_TracksCurvedSurfaceStably()
        {
            var course = CreateCourse();
            course.AddSphereDome("SphereDome_OffCenter_R10_32deg", 10f, 32f, 2.0f);

            yield return RunAndAssertCourse(
                "SphereSurface_WalkOffCenterOverDome",
                z: 1.8f,
                requireContinuousGrounding: true
            );
        }

        [UnityTest]
        public IEnumerator SphereSurface_CircularWalkOnCap_HugsSphereAndMatchesRadialNormal()
        {
            const float SphereRadius = 10f;
            const float OrbitRadius = 3.0f;
            const int WalkSteps = 150;

            _builder = new StepCourseBuilder();
            var sphereCenter = new Vector3(0f, -SphereRadius, 0f);
            _builder.CreateSphereSurface("WalkableSphere", sphereCenter, SphereRadius);

            var startSurfaceY = Mathf.Sqrt(SphereRadius * SphereRadius - OrbitRadius * OrbitRadius) - SphereRadius;
            var motor = _builder.CreateMotor(OrbitRadius, startSurfaceY + 1.05f, 0f);
            yield return WaitSteps(15);

            Assert.That(motor.IsGrounded, Is.True, "球面キャップ上で開始時に接地できなかった");

            var ungroundedSteps = 0;
            var maxRadialError = 0f;
            var minNormalDot = 1f;
            var totalAngleDegrees = 0f;
            var prevPlanar = new Vector2(motor.Position.x, motor.Position.z);

            for (var i = 0; i < WalkSteps; i++)
            {
                var pos = motor.Position;
                var radialXZ = new Vector2(pos.x, pos.z);
                var currentOrbit = radialXZ.magnitude;
                var radialDir = currentOrbit > 0.001f ? radialXZ / currentOrbit : Vector2.right;
                var tangentXZ = new Vector2(-radialDir.y, radialDir.x);
                var radiusCorrection = Mathf.Clamp((OrbitRadius - currentOrbit) * 0.5f, -0.5f, 0.5f);
                var desiredXZ = (tangentXZ + radialDir * radiusCorrection).normalized;

                motor.MoveWorld(new Vector3(desiredXZ.x, 0f, desiredXZ.y));
                yield return new WaitForFixedUpdate();

                if (!motor.IsGrounded)
                {
                    ungroundedSteps++;
                }

                var halfSegment = motor.Settings.Height * 0.5f - motor.Settings.Radius;
                var bottomHemisphereCenter = motor.Position - Vector3.up * halfSegment;
                var expectedDistance = SphereRadius + motor.Settings.Radius;
                var actualDistance = Vector3.Distance(bottomHemisphereCenter, sphereCenter);
                maxRadialError = Mathf.Max(maxRadialError, Mathf.Abs(actualDistance - expectedDistance));

                if (motor.Ground.Found)
                {
                    var expectedNormal = (motor.Ground.Point - sphereCenter).normalized;
                    var dot = Vector3.Dot(motor.Ground.Normal.normalized, expectedNormal);
                    minNormalDot = Mathf.Min(minNormalDot, dot);
                }

                var currPlanar = new Vector2(motor.Position.x, motor.Position.z);
                totalAngleDegrees += Vector2.Angle(prevPlanar, currPlanar);
                prevPlanar = currPlanar;
            }

            motor.Move(Vector2.zero);

            TestContext.Out.WriteLine(
                $"[SphereSurface_CircularWalk] totalAngle={totalAngleDegrees:F1}deg, ungroundedSteps={ungroundedSteps}, maxRadialError={maxRadialError:F4}m, minNormalDot={minNormalDot:F4}"
            );

            Assert.That(
                ungroundedSteps,
                Is.EqualTo(0),
                $"球面周回中に離地が発生した (ungroundedSteps={ungroundedSteps})"
            );
            Assert.That(
                totalAngleDegrees,
                Is.GreaterThan(120f),
                $"球面上で十分に周回移動できなかった (totalAngle={totalAngleDegrees:F1}deg)"
            );
            Assert.That(
                maxRadialError,
                Is.LessThan(0.15f),
                $"球面表面からの追従誤差が大きい (maxRadialError={maxRadialError:F4}m)"
            );
            Assert.That(
                minNormalDot,
                Is.GreaterThan(0.98f),
                $"接地法線が球面法線と一致していない (minNormalDot={minNormalDot:F4})"
            );
        }

        [UnityTest]
        public IEnumerator SphereSurface_WalkOverDome_MaintainsSurfaceSpeedParityWithFlatGround()
        {
            const float SphereRadius = 8f;
            const float EdgeAngleDegrees = 30f;
            const float TailFlat = 2.0f;

            var runwayAfterStart = StartRunwayLength + MotorStartX;
            var domeArcLength = 2f * SphereRadius * (EdgeAngleDegrees * Mathf.Deg2Rad);
            var totalSurfaceDistance = runwayAfterStart + domeArcLength + (TailFlat - GoalMargin);

            StepCourseResult flatResult = default;
            var flatGoalX = 0f;
            yield return RunFlatReference(totalSurfaceDistance, (r, gx) =>
            {
                flatResult = r;
                flatGoalX = gx;
            });

            var sphereCourse = CreateCourse();
            sphereCourse.AddSphereDome("SpeedParity_SphereDome_R8_30deg", SphereRadius, EdgeAngleDegrees, TailFlat);
            var sphereGoalX = sphereCourse.CursorX - GoalMargin;
            StepCourseResult sphereResult = default;

            yield return StepCourseRunner.Run(sphereCourse, sphereCourse.CreateMotor(MotorStartX, 1f), sphereGoalX, r =>
                sphereResult = r
            );

            Assert.That(
                flatResult.ReachedGoal,
                Is.True,
                flatResult.FormatFailureMessage("SphereDome_FlatRef", flatGoalX)
            );
            Assert.That(
                sphereResult.Snagged,
                Is.False,
                sphereResult.FormatFailureMessage("SphereDome_R8_30deg", sphereGoalX)
            );
            Assert.That(
                sphereResult.FellOut,
                Is.False,
                sphereResult.FormatFailureMessage("SphereDome_R8_30deg", sphereGoalX)
            );
            Assert.That(
                sphereResult.ReachedGoal,
                Is.True,
                sphereResult.FormatFailureMessage("SphereDome_R8_30deg", sphereGoalX)
            );
            Assert.That(
                sphereResult.UngroundedCount,
                Is.EqualTo(0),
                $"球面ドーム上で意図しない離地が発生した (ungrounded={sphereResult.UngroundedCount})"
            );

            var flatSpeed = totalSurfaceDistance / flatResult.ElapsedSeconds;
            var sphereSpeed = totalSurfaceDistance / sphereResult.ElapsedSeconds;

            TestContext.Out.WriteLine(
                $"[SphereDome_SpeedParity] surfaceDist={totalSurfaceDistance:F2}m, flat: elapsed={flatResult.ElapsedSeconds:F2}s, avgSpeed={flatSpeed:F3}m/s, sphere: elapsed={sphereResult.ElapsedSeconds:F2}s, avgSpeed={sphereSpeed:F3}m/s, ungrounded={sphereResult.UngroundedCount}"
            );

            Assert.That(
                sphereSpeed,
                Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio),
                $"球面ドームの曲面沿い平均速度 {sphereSpeed:F3}m/s が平面 {flatSpeed:F3}m/s と一致しない。経過時間は平面 {flatResult.ElapsedSeconds:F2}s、球面 {sphereResult.ElapsedSeconds:F2}s"
            );
        }

        // ---------------------------------------------------------------------
        // 3. 箱を押す（押している間の移動と箱の動きの確認）
        // ---------------------------------------------------------------------

        [UnityTest]
        public IEnumerator PushBoxCourse_LightBox_PushesForwardAndReachesGoalStably()
        {
            var course = CreateCourse();
            course.AddFlat("PushTrack", 9.0f);
            var box = course.CreateDynamicBox(
                "LightBox",
                new Vector3(1.5f, 0.5f, 0f),
                Vector3.one,
                0.5f,
                freezeRotation: true
            );
            var boxStartX = box.transform.position.x;

            var goalX = course.CursorX - GoalMargin;
            var motor = course.CreateMotor(MotorStartX, 1f);
            StepCourseResult result = default;

            yield return StepCourseRunner.Run(course, motor, goalX, r => result = r);

            var boxFinalX = box.transform.position.x;
            TestContext.Out.WriteLine(
                $"[PushBox_Light] reached={result.ReachedGoal}, elapsed={result.ElapsedSeconds:F2}s, motorX={result.FinalPosition.x:F2}, boxX={boxStartX:F2}->{boxFinalX:F2}, ungrounded={result.UngroundedCount}"
            );

            Assert.That(result.Snagged, Is.False, result.FormatFailureMessage("PushBox_Light", goalX));
            Assert.That(result.FellOut, Is.False, result.FormatFailureMessage("PushBox_Light", goalX));
            Assert.That(result.ReachedGoal, Is.True, result.FormatFailureMessage("PushBox_Light", goalX));
            Assert.That(
                result.UngroundedCount,
                Is.EqualTo(0),
                $"箱を押している間に離地が発生した (ungrounded={result.UngroundedCount})"
            );
            Assert.That(
                boxFinalX,
                Is.GreaterThan(goalX),
                $"箱がゴール位置まで押し進められていない (boxX={boxFinalX:F2}, goalX={goalX:F2})"
            );
            Assert.That(
                boxFinalX,
                Is.GreaterThan(result.FinalPosition.x),
                $"キャラクターが箱をすり抜けた (motorX={result.FinalPosition.x:F2}, boxX={boxFinalX:F2})"
            );
        }

        [UnityTest]
        public IEnumerator PushBoxCourse_MassComparison_LightBoxMovesFartherAndFasterThanHeavyBox()
        {
            const int PushSteps = 100;
            const float BoxStartX = 1.5f;

            var lightCourse = CreateCourse();
            lightCourse.AddFlat("PushTrack_Light", 14.0f);
            var lightBox = lightCourse.CreateDynamicBox(
                "LightBox",
                new Vector3(BoxStartX, 0.5f, 0f),
                Vector3.one,
                0.5f,
                freezeRotation: true
            );
            var lightMotor = lightCourse.CreateMotor(MotorStartX, 1f);
            yield return WaitSteps(SettleSteps);
            Assert.That(lightMotor.IsGrounded, Is.True);

            var lightUngrounded = 0;
            lightMotor.Move(Vector2.right);
            for (var i = 0; i < PushSteps; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!lightMotor.IsGrounded)
                {
                    lightUngrounded++;
                }
            }

            var lightBoxDeltaX = lightBox.transform.position.x - BoxStartX;
            var lightMotorFinalX = lightMotor.Position.x;
            var lightBoxFinalX = lightBox.transform.position.x;

            _builder?.Dispose();
            _builder = null;

            var heavyCourse = CreateCourse();
            heavyCourse.AddFlat("PushTrack_Heavy", 14.0f);
            var heavyBox = heavyCourse.CreateDynamicBox(
                "HeavyBox",
                new Vector3(BoxStartX, 0.5f, 0f),
                Vector3.one,
                10f,
                freezeRotation: true
            );
            var heavyMotor = heavyCourse.CreateMotor(MotorStartX, 1f);
            yield return WaitSteps(SettleSteps);
            Assert.That(heavyMotor.IsGrounded, Is.True);

            var heavyUngrounded = 0;
            heavyMotor.Move(Vector2.right);
            for (var i = 0; i < PushSteps; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!heavyMotor.IsGrounded)
                {
                    heavyUngrounded++;
                }
            }

            var heavyBoxDeltaX = heavyBox.transform.position.x - BoxStartX;
            var heavyMotorFinalX = heavyMotor.Position.x;
            var heavyBoxFinalX = heavyBox.transform.position.x;

            TestContext.Out.WriteLine(
                $"[PushBox_MassComparison] light: boxDelta={lightBoxDeltaX:F2}m, motorX={lightMotorFinalX:F2}m, ungrounded={lightUngrounded} | heavy: boxDelta={heavyBoxDeltaX:F2}m, motorX={heavyMotorFinalX:F2}m, ungrounded={heavyUngrounded}"
            );

            Assert.That(lightBoxDeltaX, Is.GreaterThan(2.0f), $"軽い箱の移動距離が不足している ({lightBoxDeltaX:F2}m)");
            Assert.That(heavyBoxDeltaX, Is.GreaterThan(0.1f), $"重い箱がほとんど動いていない ({heavyBoxDeltaX:F2}m)");
            Assert.That(
                lightBoxDeltaX,
                Is.GreaterThan(heavyBoxDeltaX + 1.0f),
                $"軽い箱({lightBoxDeltaX:F2}m)が重い箱({heavyBoxDeltaX:F2}m)より十分大きく動いていない"
            );
            Assert.That(
                lightMotorFinalX,
                Is.GreaterThan(heavyMotorFinalX + 1.0f),
                $"軽い箱を押す方が重い箱より速く進めていない (light={lightMotorFinalX:F2}, heavy={heavyMotorFinalX:F2})"
            );
            Assert.That(lightBoxFinalX, Is.GreaterThan(lightMotorFinalX), "軽い箱をすり抜けた");
            Assert.That(heavyBoxFinalX, Is.GreaterThan(heavyMotorFinalX), "重い箱をすり抜けた");
            Assert.That(lightUngrounded, Is.EqualTo(0), $"軽い箱を押している間に離地した ({lightUngrounded})");
            Assert.That(heavyUngrounded, Is.EqualTo(0), $"重い箱を押している間に離地した ({heavyUngrounded})");
        }

        [UnityTest]
        public IEnumerator PushBoxCourse_SequentialBoxes_PushesAllBoxesAndReachesGoal()
        {
            var course = CreateCourse();
            course.AddFlat("PushTrack_Seq", 11.0f);
            var box1 = course.CreateDynamicBox(
                "SeqBox1",
                new Vector3(1.5f, 0.5f, 0f),
                Vector3.one,
                0.5f,
                freezeRotation: true
            );
            var box2 = course.CreateDynamicBox(
                "SeqBox2",
                new Vector3(4.5f, 0.5f, 0f),
                Vector3.one,
                0.5f,
                freezeRotation: true
            );
            var box1Start = box1.transform.position.x;
            var box2Start = box2.transform.position.x;

            var goalX = course.CursorX - GoalMargin;
            var motor = course.CreateMotor(MotorStartX, 1f);
            StepCourseResult result = default;

            yield return StepCourseRunner.Run(course, motor, goalX, r => result = r);

            var box1Delta = box1.transform.position.x - box1Start;
            var box2Delta = box2.transform.position.x - box2Start;

            TestContext.Out.WriteLine(
                $"[PushBox_Sequential] reached={result.ReachedGoal}, elapsed={result.ElapsedSeconds:F2}s, box1Delta={box1Delta:F2}m, box2Delta={box2Delta:F2}m, ungrounded={result.UngroundedCount}"
            );

            Assert.That(result.Snagged, Is.False, result.FormatFailureMessage("PushBox_Sequential", goalX));
            Assert.That(result.FellOut, Is.False, result.FormatFailureMessage("PushBox_Sequential", goalX));
            Assert.That(result.ReachedGoal, Is.True, result.FormatFailureMessage("PushBox_Sequential", goalX));
            Assert.That(
                result.UngroundedCount,
                Is.EqualTo(0),
                $"連続箱押し中に離地した (ungrounded={result.UngroundedCount})"
            );
            Assert.That(box1Delta, Is.GreaterThan(2.0f), $"1個目の箱が十分に押されていない ({box1Delta:F2}m)");
            Assert.That(box2Delta, Is.GreaterThan(2.0f), $"2個目の箱が十分に押されていない ({box2Delta:F2}m)");
        }

        // ---------------------------------------------------------------------
        // 4. 箱に押される（外から押されたときのキャラクターの反応の確認）
        // ---------------------------------------------------------------------

        [UnityTest]
        public IEnumerator PushedByBox_KinematicBoxPushesStandingCharacter_DisplacesWithoutClippingAndStaysGrounded()
        {
            const int PushSteps = 75;
            const float BoxHalfWidth = 1.0f;

            var course = CreateCourse();
            course.AddFlat("PushedTrack", 14.0f);
            var pusher = course.CreateKinematicPusherBox(
                "KinematicPusher",
                new Vector3(-2.3f, 1.0f, 0f),
                new Vector3(BoxHalfWidth * 2f, 2f, 2f),
                new Vector3(3.0f, 0f, 0f)
            );
            var motor = course.CreateMotor(0f, 1f);
            yield return WaitSteps(SettleSteps);
            Assert.That(motor.IsGrounded, Is.True, "押される前に接地できていない");

            var ungroundedSteps = 0;
            var maxPenetration = 0f;
            var maxVerticalDrift = 0f;
            var initialY = motor.Position.y;

            for (var i = 0; i < PushSteps; i++)
            {
                yield return new WaitForFixedUpdate();

                if (!motor.IsGrounded)
                {
                    ungroundedSteps++;
                }

                var boxFrontX = pusher.transform.position.x + BoxHalfWidth;
                var minExpectedMotorX = boxFrontX + motor.Settings.Radius;
                var penetration = minExpectedMotorX - motor.Position.x;
                if (penetration > maxPenetration)
                {
                    maxPenetration = penetration;
                }

                maxVerticalDrift = Mathf.Max(maxVerticalDrift, Mathf.Abs(motor.Position.y - initialY));
            }

            var finalBoxFrontX = pusher.transform.position.x + BoxHalfWidth;
            TestContext.Out.WriteLine(
                $"[PushedByBox_KinematicStanding] motorPos=({motor.Position.x:F3}, {motor.Position.y:F3}, {motor.Position.z:F3}), boxFrontX={finalBoxFrontX:F3}, maxPenetration={maxPenetration:F3}m, maxVerticalDrift={maxVerticalDrift:F3}m, ungroundedSteps={ungroundedSteps}"
            );

            Assert.That(
                motor.Position.x,
                Is.GreaterThan(3.0f),
                $"キネマティック箱に十分に押し出されていない (motorX={motor.Position.x:F3}, boxFrontX={finalBoxFrontX:F3})"
            );
            Assert.That(
                motor.Position.x,
                Is.GreaterThanOrEqualTo(finalBoxFrontX + motor.Settings.Radius - 0.1f),
                $"キネマティック箱にめり込み・貫通している (motorX={motor.Position.x:F3}, boxFrontX={finalBoxFrontX:F3})"
            );
            Assert.That(
                maxPenetration,
                Is.LessThan(0.15f),
                $"押し出し中に過大なめり込みが発生した (maxPenetration={maxPenetration:F3}m)"
            );
            Assert.That(
                ungroundedSteps,
                Is.EqualTo(0),
                $"横から押された際に意図しない離地が発生した (ungroundedSteps={ungroundedSteps})"
            );
            Assert.That(
                maxVerticalDrift,
                Is.LessThan(0.15f),
                $"横から押された際に上下方向へ大きく浮き・沈みが発生した (maxVerticalDrift={maxVerticalDrift:F3}m)"
            );
        }

        [UnityTest]
        public IEnumerator PushedByBox_KinematicBoxPushesWalkingCharacterLaterally_DeflectsWithoutClipping()
        {
            const int PushSteps = 75;
            const float BoxHalfDepth = 1.0f;

            var course = CreateCourse();
            course.AddFlat("PushedLateralTrack", 14.0f);
            var pusher = course.CreateKinematicPusherBox(
                "LateralKinematicPusher",
                new Vector3(5.0f, 1.0f, -2.2f),
                new Vector3(16f, 2f, BoxHalfDepth * 2f),
                new Vector3(0f, 0f, 2.0f)
            );
            var motor = course.CreateMotor(0f, 1f, 0f);
            yield return WaitSteps(SettleSteps);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Move(Vector2.right);
            var ungroundedSteps = 0;
            var maxPenetrationZ = 0f;

            for (var i = 0; i < PushSteps; i++)
            {
                yield return new WaitForFixedUpdate();

                if (!motor.IsGrounded)
                {
                    ungroundedSteps++;
                }

                var boxFrontZ = pusher.transform.position.z + BoxHalfDepth;
                var penetrationZ = boxFrontZ + motor.Settings.Radius - motor.Position.z;
                if (penetrationZ > maxPenetrationZ)
                {
                    maxPenetrationZ = penetrationZ;
                }
            }

            motor.Move(Vector2.zero);

            var finalBoxFrontZ = pusher.transform.position.z + BoxHalfDepth;
            TestContext.Out.WriteLine(
                $"[PushedByBox_LateralWalking] motorPos=({motor.Position.x:F3}, {motor.Position.y:F3}, {motor.Position.z:F3}), boxFrontZ={finalBoxFrontZ:F3}, maxPenetrationZ={maxPenetrationZ:F3}m, ungroundedSteps={ungroundedSteps}"
            );

            Assert.That(
                motor.Position.z,
                Is.GreaterThan(1.5f),
                $"側面から押されたのに Z 方向へ押し出されていない (motorZ={motor.Position.z:F3})"
            );
            Assert.That(
                motor.Position.z,
                Is.GreaterThanOrEqualTo(finalBoxFrontZ + motor.Settings.Radius - 0.1f),
                $"側面から押す箱にめり込み・貫通している (motorZ={motor.Position.z:F3}, boxFrontZ={finalBoxFrontZ:F3})"
            );
            Assert.That(
                maxPenetrationZ,
                Is.LessThan(0.15f),
                $"側面押し出し中に過大なめり込みが発生した (maxPenetrationZ={maxPenetrationZ:F3}m)"
            );
            Assert.That(
                motor.Position.x,
                Is.GreaterThan(3.0f),
                $"側面から押されながらの前進ができていない (motorX={motor.Position.x:F3})"
            );
            Assert.That(
                ungroundedSteps,
                Is.EqualTo(0),
                $"側面押し出し中に離地が発生した (ungroundedSteps={ungroundedSteps})"
            );
        }

        [UnityTest]
        public IEnumerator PushedByBox_DynamicMovingBox_PushesStandingCharacterWithoutClipping()
        {
            const int PushSteps = 75;
            const float BoxHalfWidth = 1.0f;

            var course = CreateCourse();
            course.AddFlat("PushedDynamicTrack", 14.0f);
            var box = course.CreateDynamicBox(
                "HeavyDynamicPusher",
                new Vector3(-2.0f, 1.0f, 0f),
                new Vector3(BoxHalfWidth * 2f, 2f, 2f),
                20f,
                freezeRotation: true
            );
            var motor = course.CreateMotor(0f, 1f);
            yield return WaitSteps(SettleSteps);
            Assert.That(motor.IsGrounded, Is.True, "押される前に接地できていない");

            var boxBody = box.GetComponent<DotsDynamicBodyProxy>();
            boxBody.LinearVelocity = new Vector3(4.0f, 0f, 0f);

            var ungroundedSteps = 0;
            var maxPenetration = 0f;

            for (var i = 0; i < PushSteps; i++)
            {
                // 摩擦で止まらないよう一定推力を与え続けてキャラクターへ押し当てる
                boxBody.AddForce(new Vector3(120f, 0f, 0f), ForceMode.Force);
                yield return new WaitForFixedUpdate();

                if (!motor.IsGrounded)
                {
                    ungroundedSteps++;
                }

                var boxFrontX = boxBody.Position.x + BoxHalfWidth;
                var penetration = boxFrontX + motor.Settings.Radius - motor.Position.x;
                if (penetration > maxPenetration)
                {
                    maxPenetration = penetration;
                }
            }

            var finalBoxFrontX = boxBody.Position.x + BoxHalfWidth;
            TestContext.Out.WriteLine(
                $"[PushedByBox_DynamicStanding] motorPos=({motor.Position.x:F3}, {motor.Position.y:F3}, {motor.Position.z:F3}), boxFrontX={finalBoxFrontX:F3}, boxVelX={boxBody.LinearVelocity.x:F3}, maxPenetration={maxPenetration:F3}m, ungroundedSteps={ungroundedSteps}"
            );

            Assert.That(
                motor.Position.x,
                Is.GreaterThan(0.5f),
                $"重い動的箱に押されたのにキャラクターが押し動かされていない (motorX={motor.Position.x:F3}, boxFrontX={finalBoxFrontX:F3})"
            );
            Assert.That(
                motor.Position.x,
                Is.GreaterThanOrEqualTo(finalBoxFrontX + motor.Settings.Radius - 0.1f),
                $"動的箱にめり込み・貫通している (motorX={motor.Position.x:F3}, boxFrontX={finalBoxFrontX:F3})"
            );
            Assert.That(
                ungroundedSteps,
                Is.EqualTo(0),
                $"動的箱に押された際に意図しない離地が発生した (ungroundedSteps={ungroundedSteps})"
            );
        }
    }
}
