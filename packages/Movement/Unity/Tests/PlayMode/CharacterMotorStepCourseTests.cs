using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorStepCourseTests
    {
        private const float StartRunwayLength = 3f;
        private const float MotorStartX = -1.5f;
        private const float GoalMargin = 0.5f;
        private const float SpeedParityToleranceRatio = 0.05f;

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
            float lateralInput = 0f
        )
        {
            var goalX = _builder.CursorX - GoalMargin;
            var motor = _builder.CreateMotor(MotorStartX, startY + 1f);
            StepCourseResult result = default;

            yield return StepCourseRunner.Run(
                _builder,
                motor,
                goalX,
                r => result = r,
                inputMagnitude,
                lateralInput: lateralInput
            );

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
        }

        [UnityTest]
        public IEnumerator SnagDetector_ImpassableStep_DetectsSnagWithSectionNameAndPosition()
        {
            var course = CreateCourse();
            course.AddSingleStepUp("Wall_0.60m", 0.60f, 0f, 3f);

            var goalX = course.CursorX - GoalMargin;
            var motor = course.CreateMotor(MotorStartX, 1f);
            StepCourseResult result = default;

            yield return StepCourseRunner.Run(course, motor, goalX, r => result = r);

            Assert.That(result.Snagged, Is.True, "MaxStepHeight を超える 0.60m 段差を引っ掛かりとして検出できなかった");
            Assert.That(result.ReachedGoal, Is.False);
            Assert.That(result.Section.Name, Is.EqualTo("Wall_0.60m"));
            Assert.That(result.FinalPosition.x, Is.LessThan(0f));
            Assert.That(result.FormatFailureMessage("ImpassableStep", goalX), Does.Contain("Wall_0.60m"));
        }

        [UnityTest]
        public IEnumerator SingleSteps_MicroAndLowHeights_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("SingleStep_0.02m", 0.02f, 1.5f, 1.5f)
                .AddSingleStepUp("SingleStep_0.03m", 0.03f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.05m", 0.05f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.08m", 0.08f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.12m", 0.12f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.15m", 0.15f, 1.0f, 2.0f);

            yield return RunAndAssertCourse("SingleSteps_MicroAndLow");
        }

        [UnityTest]
        public IEnumerator SingleSteps_MediumAndHighHeights_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("SingleStep_0.20m", 0.20f, 1.5f, 1.5f)
                .AddSingleStepUp("SingleStep_0.25m", 0.25f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.30m", 0.30f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.35m", 0.35f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.40m", 0.40f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.44m", 0.44f, 1.0f, 1.5f)
                .AddSingleStepUp("SingleStep_0.45m", 0.45f, 1.0f, 2.0f);

            yield return RunAndAssertCourse("SingleSteps_MediumAndHigh");
        }

        [UnityTest]
        public IEnumerator SingleSteps_SlowWalk_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("SingleStep_Slow_0.02m", 0.02f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_Slow_0.05m", 0.05f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_Slow_0.15m", 0.15f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_Slow_0.30m", 0.30f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_Slow_0.44m", 0.44f, 1.0f, 1.5f);

            yield return RunAndAssertCourse("SingleSteps_SlowWalk", 0f, 0.3f);
        }

        [UnityTest]
        public IEnumerator SingleStepDowns_VariousHeights_WalksThroughWithoutSnag()
        {
            const float StartY = 2.0f;
            var course = CreateCourse(StartY);
            course
                .AddSingleStepDown("StepDown_0.05m", 0.05f, 1.5f, 1.5f)
                .AddSingleStepDown("StepDown_0.15m", 0.15f, 1.0f, 1.5f)
                .AddSingleStepDown("StepDown_0.30m", 0.30f, 1.0f, 1.5f)
                .AddSingleStepDown("StepDown_0.45m", 0.45f, 1.0f, 2.0f);

            yield return RunAndAssertCourse("SingleStepDowns", StartY);
        }

        [UnityTest]
        public IEnumerator Staircase_Gentle_Riser015_Tread050_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R015_T050", 6, 0.15f, 0.50f, 2.0f)
                .AddStaircaseDown("StairsDown_R015_T050", 6, 0.15f, 0.50f, 2.0f);

            yield return RunAndAssertCourse("Staircase_Gentle");
        }

        [UnityTest]
        public IEnumerator Staircase_Standard_Riser020_Tread035_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R020_T035", 6, 0.20f, 0.35f, 2.0f)
                .AddStaircaseDown("StairsDown_R020_T035", 6, 0.20f, 0.35f, 2.0f);

            yield return RunAndAssertCourse("Staircase_Standard");
        }

        [UnityTest]
        public IEnumerator Staircase_NarrowTread_Riser020_Tread025_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R020_T025", 6, 0.20f, 0.25f, 2.0f)
                .AddStaircaseDown("StairsDown_R020_T025", 6, 0.20f, 0.25f, 2.0f);

            yield return RunAndAssertCourse("Staircase_NarrowTread");
        }

        [UnityTest]
        public IEnumerator Staircase_VeryNarrowTread_Riser018_Tread018_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R018_T018", 8, 0.18f, 0.18f, 2.0f)
                .AddStaircaseDown("StairsDown_R018_T018", 8, 0.18f, 0.18f, 2.0f);

            yield return RunAndAssertCourse("Staircase_VeryNarrowTread");
        }

        [UnityTest]
        public IEnumerator Staircase_HighRiser_Riser035_Tread040_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R035_T040", 5, 0.35f, 0.40f, 2.0f)
                .AddStaircaseDown("StairsDown_R035_T040", 5, 0.35f, 0.40f, 2.0f);

            yield return RunAndAssertCourse("Staircase_HighRiser");
        }

        [UnityTest]
        public IEnumerator Staircase_HighRiserNarrowTread_Riser035_Tread025_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R035_T025", 5, 0.35f, 0.25f, 2.0f)
                .AddStaircaseDown("StairsDown_R035_T025", 5, 0.35f, 0.25f, 2.0f);

            yield return RunAndAssertCourse("Staircase_HighRiserNarrowTread");
        }

        [UnityTest]
        public IEnumerator Staircase_SteepNarrow_Riser025_Tread015_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R025_T015", 6, 0.25f, 0.15f, 2.0f)
                .AddStaircaseDown("StairsDown_R025_T015", 6, 0.25f, 0.15f, 2.0f);

            yield return RunAndAssertCourse("Staircase_SteepNarrow");
        }

        [UnityTest]
        public IEnumerator Staircase_NearLimitRiser_Riser040_Tread030_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R040_T030", 5, 0.40f, 0.30f, 2.0f)
                .AddStaircaseDown("StairsDown_R040_T030", 5, 0.40f, 0.30f, 2.0f);

            yield return RunAndAssertCourse("Staircase_NearLimitRiser");
        }

        [UnityTest]
        public IEnumerator Staircase_SlowWalk_Riser020_Tread030_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_Slow_R020_T030", 5, 0.20f, 0.30f, 2.0f)
                .AddStaircaseDown("StairsDown_Slow_R020_T030", 5, 0.20f, 0.30f, 2.0f);

            yield return RunAndAssertCourse("Staircase_SlowWalk", 0f, 0.3f);
        }

        [UnityTest]
        public IEnumerator Staircase_LowRiserNarrowTread_Riser008_Tread020_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R008_T020", 8, 0.08f, 0.20f, 2.0f)
                .AddStaircaseDown("StairsDown_R008_T020", 8, 0.08f, 0.20f, 2.0f);

            yield return RunAndAssertCourse("Staircase_LowRiserNarrowTread");
        }

        [UnityTest]
        public IEnumerator Grooves_VariousWidthsAndDepths_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddGrooveSequence("Groove_Narrow_W020_D015", 4, 0.20f, 0.15f, 0.60f, 1.5f)
                .AddGrooveSequence("Groove_Medium_W050_D025", 4, 0.50f, 0.25f, 0.60f, 1.5f)
                .AddGrooveSequence("Groove_Wide_W100_D030", 3, 1.00f, 0.30f, 0.80f, 1.5f)
                .AddGrooveSequence("Groove_VeryWide_W140_D035", 3, 1.40f, 0.35f, 0.80f, 1.5f)
                .AddGrooveSequence("Groove_TightSeries_W035_D020", 5, 0.35f, 0.20f, 0.25f, 2.0f);

            yield return RunAndAssertCourse("Grooves_VariousWidthsAndDepths");
        }

        [UnityTest]
        public IEnumerator ConsecutiveSteps_VariousIntervals_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddConsecutiveSteps("Consecutive_VeryTightLow_H012_B020_G020", 6, 0.12f, 0.20f, 0.20f, 1.5f)
                .AddConsecutiveSteps("Consecutive_Tight_H020_B030_G030", 5, 0.20f, 0.30f, 0.30f, 1.5f)
                .AddConsecutiveSteps("Consecutive_Medium_H025_B040_G060", 4, 0.25f, 0.40f, 0.60f, 1.5f)
                .AddConsecutiveSteps("Consecutive_Wide_H035_B050_G110", 4, 0.35f, 0.50f, 1.10f, 2.0f);

            yield return RunAndAssertCourse("ConsecutiveSteps_VariousIntervals");
        }

        [UnityTest]
        public IEnumerator LowUnevenRoad_VariousPatterns_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddLowUnevenRoad(
                    "Uneven_MicroLips_Tile025",
                    new[] { 0.01f, 0.02f, 0.03f, 0.02f, 0.04f, 0.01f, 0.03f, 0.0f, 0.02f, 0.05f },
                    0.25f,
                    1.5f
                )
                .AddLowUnevenRoad(
                    "Uneven_Cobblestone_Tile030",
                    new[] { 0.03f, 0.08f, 0.02f, 0.10f, 0.05f, 0.12f, 0.04f, 0.09f, 0.01f, 0.07f },
                    0.30f,
                    1.5f
                )
                .AddLowUnevenRoad(
                    "Uneven_FineRipples_Tile015",
                    new[] { 0.04f, 0.0f, 0.06f, 0.02f, 0.08f, 0.01f, 0.05f, 0.0f, 0.07f, 0.03f, 0.06f, 0.02f },
                    0.15f,
                    1.5f
                )
                .AddLowUnevenRoad(
                    "Uneven_ModerateBumps_Tile045",
                    new[] { 0.05f, 0.15f, 0.08f, 0.20f, 0.10f, 0.18f, 0.04f, 0.14f, 0.06f, 0.0f },
                    0.45f,
                    2.0f
                );

            yield return RunAndAssertCourse("LowUnevenRoad_VariousPatterns");
        }

        [UnityTest]
        public IEnumerator Grooves_DeepWithinStepLimit_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddGrooveSequence("Groove_DeepMedium_W060_D040", 3, 0.60f, 0.40f, 0.80f, 1.5f)
                .AddGrooveSequence("Groove_DeepWide_W100_D042", 3, 1.00f, 0.42f, 0.80f, 1.5f)
                .AddGrooveSequence("Groove_DeepVeryWide_W130_D044", 3, 1.30f, 0.44f, 0.80f, 2.0f);

            yield return RunAndAssertCourse("Grooves_DeepWithinStepLimit");
        }

        [UnityTest]
        public IEnumerator ConsecutiveSteps_ThinCurbs_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddConsecutiveSteps("Consecutive_ThinLow_H015_B006_G040", 5, 0.15f, 0.06f, 0.40f, 1.5f)
                .AddConsecutiveSteps("Consecutive_ThinMed_H025_B008_G060", 4, 0.25f, 0.08f, 0.60f, 2.0f);

            yield return RunAndAssertCourse("ConsecutiveSteps_ThinCurbs");
        }

        [UnityTest]
        public IEnumerator ConsecutiveSteps_HighTightGaps_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddConsecutiveSteps("Consecutive_HighTight_H035_B030_G050", 4, 0.35f, 0.30f, 0.50f, 1.5f)
                .AddConsecutiveSteps("Consecutive_NearLimit_H040_B040_G080", 3, 0.40f, 0.40f, 0.80f, 2.0f);

            yield return RunAndAssertCourse("ConsecutiveSteps_HighTightGaps");
        }

        [UnityTest]
        public IEnumerator LowUnevenRoad_SlowWalk_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddLowUnevenRoad(
                    "Uneven_SlowMicro_Tile020",
                    new[] { 0.015f, 0.025f, 0.01f, 0.03f, 0.02f, 0.04f, 0.015f, 0.035f },
                    0.20f,
                    1.5f
                )
                .AddLowUnevenRoad(
                    "Uneven_SlowCobble_Tile025",
                    new[] { 0.04f, 0.10f, 0.03f, 0.12f, 0.06f, 0.14f, 0.02f, 0.08f },
                    0.25f,
                    2.0f
                );

            yield return RunAndAssertCourse("LowUnevenRoad_SlowWalk", 0f, 0.3f);
        }

        [UnityTest]
        public IEnumerator FullCourse_AllTerrainCategories_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("Full_SingleStep_0.15m", 0.15f, 1.0f, 1.5f)
                .AddSingleStepUp("Full_SingleStep_0.35m", 0.35f, 1.0f, 1.5f)
                .AddStaircaseUp("Full_StairsUp_R020_T035", 5, 0.20f, 0.35f, 1.5f)
                .AddStaircaseDown("Full_StairsDown_R020_T035", 5, 0.20f, 0.35f, 1.5f)
                .AddGrooveSequence("Full_Grooves_W050_D025", 3, 0.50f, 0.25f, 0.60f, 1.5f)
                .AddConsecutiveSteps("Full_Consecutive_H025_B040_G060", 3, 0.25f, 0.40f, 0.60f, 1.5f)
                .AddLowUnevenRoad(
                    "Full_LowUneven_Cobblestone",
                    new[] { 0.03f, 0.08f, 0.02f, 0.10f, 0.05f, 0.12f, 0.04f, 0.09f },
                    0.30f,
                    2.0f
                );

            yield return RunAndAssertCourse("FullCourse_AllTerrainCategories");
        }

        [UnityTest]
        public IEnumerator ConsecutiveSteps_ThinHighBars_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddConsecutiveSteps("Consecutive_ThinHigh_H035_B006_G060", 4, 0.35f, 0.06f, 0.60f, 1.5f)
                .AddConsecutiveSteps("Consecutive_ThinNearLimit_H040_B008_G080", 3, 0.40f, 0.08f, 0.80f, 2.0f);

            yield return RunAndAssertCourse("ConsecutiveSteps_ThinHighBars");
        }

        [UnityTest]
        public IEnumerator NarrowPlatform_WithDeepDropBehind_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddNarrowPlatformWithDrop("NarrowDrop_H025_L025_D060", 0.25f, 0.25f, 0.60f, 2.0f)
                .AddNarrowPlatformWithDrop("NarrowDrop_H035_L020_D070", 0.35f, 0.20f, 0.70f, 2.0f);

            yield return RunAndAssertCourse("NarrowPlatform_WithDeepDropBehind");
        }

        [UnityTest]
        public IEnumerator Staircase_UltraNarrowTread_Riser025_Tread010_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddStaircaseUp("StairsUp_R025_T010", 6, 0.25f, 0.10f, 2.0f)
                .AddStaircaseDown("StairsDown_R025_T010", 6, 0.25f, 0.10f, 2.0f);

            yield return RunAndAssertCourse("Staircase_UltraNarrowTread");
        }

        [UnityTest]
        public IEnumerator SingleSteps_VerySlowWalk_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("SingleStep_VerySlow_0.20m", 0.20f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_VerySlow_0.35m", 0.35f, 1.0f, 1.0f)
                .AddSingleStepUp("SingleStep_VerySlow_0.42m", 0.42f, 1.0f, 1.5f);

            yield return RunAndAssertCourse("SingleSteps_VerySlowWalk", 0f, 0.2f);
        }

        [UnityTest]
        public IEnumerator SideWallSteps_PressingAgainstWall_WalksThroughWithoutSnag()
        {
            var course = CreateCourse();
            course
                .AddSingleStepUp("WallStep_0.20m", 0.20f, 1.0f, 1.5f)
                .AddSingleStepUp("WallStep_0.35m", 0.35f, 1.0f, 1.5f)
                .AddStaircaseUp("WallStairs_R020_T030", 4, 0.20f, 0.30f, 2.0f);
            course.AddSideWall("RightSideWall", course.StartX, course.CursorX, 0.55f);

            yield return RunAndAssertCourse("SideWallSteps_PressingAgainstWall", 0f, 1f, 0.35f);
        }

        [UnityTest]
        public IEnumerator StepCourses_MaintainFlatGroundHorizontalSpeed()
        {
            var flatCourse = CreateCourse();
            flatCourse.AddFlat("SpeedParity_Flat", 13.5f);
            var flatGoalX = flatCourse.CursorX - GoalMargin;
            StepCourseResult flatResult = default;

            yield return StepCourseRunner.Run(flatCourse, flatCourse.CreateMotor(MotorStartX, 1f), flatGoalX, r =>
                flatResult = r
            );

            _builder?.Dispose();
            _builder = null;

            var stepCourse = CreateCourse();
            stepCourse
                .AddSingleStepUp("SpeedParity_StepUp_0.25m", 0.25f, 1.0f, 1.5f)
                .AddStaircaseUp("SpeedParity_StairsUp_R020_T035", 5, 0.20f, 0.35f, 1.5f)
                .AddStaircaseDown("SpeedParity_StairsDown_R020_T035", 5, 0.20f, 0.35f, 1.5f)
                .AddSingleStepDown("SpeedParity_StepDown_0.25m", 0.25f, 1.0f, 1.5f)
                .AddFlat("SpeedParity_TailFlat", 2.0f);
            var stepGoalX = stepCourse.CursorX - GoalMargin;
            StepCourseResult stepResult = default;

            yield return StepCourseRunner.Run(stepCourse, stepCourse.CreateMotor(MotorStartX, 1f), stepGoalX, r =>
                stepResult = r
            );

            Assert.That(
                stepGoalX,
                Is.EqualTo(flatGoalX).Within(0.001f),
                "平面コースと段差コースで計測距離が揃っていない"
            );
            Assert.That(
                flatResult.ReachedGoal,
                Is.True,
                flatResult.FormatFailureMessage("SpeedParity_Flat", flatGoalX)
            );
            Assert.That(stepResult.Snagged, Is.False, stepResult.FormatFailureMessage("SpeedParity_Steps", stepGoalX));
            Assert.That(stepResult.FellOut, Is.False, stepResult.FormatFailureMessage("SpeedParity_Steps", stepGoalX));
            Assert.That(
                stepResult.ReachedGoal,
                Is.True,
                stepResult.FormatFailureMessage("SpeedParity_Steps", stepGoalX)
            );

            var distance = flatGoalX - MotorStartX;
            var flatSpeed = distance / flatResult.ElapsedSeconds;
            var stepSpeed = distance / stepResult.ElapsedSeconds;

            TestContext.Out.WriteLine(
                $"[SpeedParity] distance={distance:F2}m, flat: elapsed={flatResult.ElapsedSeconds:F2}s, avgSpeed={flatSpeed:F3}m/s, steps: elapsed={stepResult.ElapsedSeconds:F2}s, avgSpeed={stepSpeed:F3}m/s"
            );

            Assert.That(
                stepSpeed,
                Is.EqualTo(flatSpeed).Within(flatSpeed * SpeedParityToleranceRatio),
                $"段差コースの平均水平速度 {stepSpeed:F3}m/s が平面コース {flatSpeed:F3}m/s と一致しない。経過時間は平面 {flatResult.ElapsedSeconds:F2}s、段差 {stepResult.ElapsedSeconds:F2}s、距離 {distance:F2}m"
            );
        }
    }
}
