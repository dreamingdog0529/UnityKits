using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    // Frozen F-reopen calibration test contract fixing the 5 PlayMode M verification entry points,
    // fixed small-terrain inputs, 7 real-path injection sites, and expected evidence sets.
    // Legacy best-of-5 zero-alloc selection, main-thread fake allocation loops, and hardcoded true JSON summaries
    // have been removed; M-core/M-hooks/M-trace will connect the real native profiler and trace harness.
    [Category("CrowdMeasurementVerification")]
    public sealed class CrowdMeasurementVerificationTests
    {
        public const string OutputDirEnvVar = "CROWD_MEASUREMENT_VERIFY_OUTPUT_DIR";
        public const int CalibrationExtentX = 64;
        public const int CalibrationExtentY = 32;
        public const int CalibrationExtentZ = 64;
        public const float CalibrationVoxelSizeMeters = 1.0f;
        public const int CalibrationAgentsPerMode = 32;
        public const int CalibrationGoalCount = 4;
        public const int ZeroAllocControlRequiredAttempts = 5;
        public const int SingleControlLargeBytes = 4096;
        public const int SingleControlSmallBytes = 64;

        [UnityTest]
        public IEnumerator ClockCalibration_EmptySerialAndParallelJobs_VerifyOrderAndWorkerOverlap()
        {
            AssertNotConnected(nameof(ClockCalibration_EmptySerialAndParallelJobs_VerifyOrderAndWorkerOverlap));
            yield break;
        }

        [UnityTest]
        public IEnumerator GcProbe_ZeroAllocAndIntentionalSingleAllocNegatives_DetectEveryPhase()
        {
            AssertNotConnected(nameof(GcProbe_ZeroAllocAndIntentionalSingleAllocNegatives_DetectEveryPhase));
            yield break;
        }

        [Test]
        public void PenetrationAndDeadlockOracle_PositiveAndNegativeControls_MatchExactContract()
        {
            AssertNotConnected(nameof(PenetrationAndDeadlockOracle_PositiveAndNegativeControls_MatchExactContract));
        }

        [Test]
        public void MemoryPeakOracle_TransientSpikeAndBorrowAccounting_DetectViolations()
        {
            AssertNotConnected(nameof(MemoryPeakOracle_TransientSpikeAndBorrowAccounting_DetectViolations));
        }

        [Test]
        public void CurrentMainDiagnostic_LegacyDestructionBoxAndEnvUnspecified_RecordedAsFailure()
        {
            AssertNotConnected(nameof(CurrentMainDiagnostic_LegacyDestructionBoxAndEnvUnspecified_RecordedAsFailure));
        }

        private static void AssertNotConnected(string methodName)
        {
            var contract = CrowdGateContract.LoadFromEnvironment();
            var fullName = typeof(CrowdMeasurementVerificationTests).FullName + "." + methodName;
            var ids = contract.GetPlannedCaseIdsForTest(fullName);
            Assert.Fail($"F-reopen skeleton: {fullName} ({ids.Length} frozen cases) is not connected.");
        }
    }
}
