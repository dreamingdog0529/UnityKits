using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.Crowd.Internal;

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

        public const string ClockCalibrationCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.clock_calibration.calibration";
        public const string GcZeroAndSingleCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.gc_zero_and_single_controls.calibration";
        public const string GcMutationAndRayCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.mutation_and_ray_collect.calibration";
        public const string GcSoSmallNormalEnFwdCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_normal_en_fwd.load_control";
        public const string GcSoSmallNormalDisFwdCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_normal_dis_fwd.load_control";
        public const string GcSoSmallNormalDisRevCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_normal_dis_rev.load_control";
        public const string GcSoSmallNormalEnRevCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_normal_en_rev.load_control";
        public const string GcSoSmallNormalUnloadedCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_normal_unloaded.load_control";
        public const string GcSoSmallMutEnFwdCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_mut_en_fwd.load_control";
        public const string GcSoSmallMutDisFwdCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_mut_dis_fwd.load_control";
        public const string GcSoSmallMutDisRevCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_mut_dis_rev.load_control";
        public const string GcSoSmallMutEnRevCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.so_load_small_mut_en_rev.load_control";
        public const string InjectWarmupCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_warmup.negative_probe";
        public const string InjectDestructionApplyCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_destructionapply.negative_probe";
        public const string InjectGroundStepCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_groundstep.negative_probe";
        public const string InjectSurfaceStepCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_surfacestep.negative_probe";
        public const string InjectAirStepCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_airstep.negative_probe";
        public const string InjectPostDrainCollectCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_postdraincollect.negative_probe";
        public const string InjectTransformSyncCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.inject_transformsync.negative_probe";
        public const string EtaOracleCaseId =
            "M.synthetic_eta.64x32x64m.1p00m.T1.0-100-0.1g.dense.on.auto.eta_and_deadlock_oracle.calibration";
        public const string NativeAllocatorCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.0-0-0.0g.na.na.na.native_allocator_calibration.calibration";
        public const string MainDiagnosticsCaseId =
            "M.cal_small.64x32x64m.1p00m.T1.32-32-32.4g.normal.off.auto.current_main_diagnostics.diagnostic";
        public const string LegacyBox8Is12CaseId =
            "G2.urban.256x64x256m.1p00m.T1.600-250-150.4g.normal.off.auto.legacy_box8_is_12.negative_probe";

        internal static readonly CrowdInjectionSite[] RequiredInjectionSites =
        {
            CrowdInjectionSite.Warmup,
            CrowdInjectionSite.DestructionApply,
            CrowdInjectionSite.GroundStep,
            CrowdInjectionSite.SurfaceStep,
            CrowdInjectionSite.AirStep,
            CrowdInjectionSite.PostDrainCollect,
            CrowdInjectionSite.TransformSync,
        };

        internal static readonly string[] RequiredEvidenceTypes =
        {
            "native_trace_bin",
            "nunit_xml",
            "profiler_raw",
            "raw_json",
            "reextract_json",
            "unity_log",
        };

        internal static readonly int3 LegacyBox8MinChunk = new int3(7, 0, 7);
        internal static readonly int3 LegacyBox8MaxChunk = new int3(9, 1, 8);

        private static readonly Dictionary<string, string[]> _expectedCaseMap = new Dictionary<string, string[]>(
            StringComparer.Ordinal
        )
        {
            [nameof(ClockCalibration_EmptySerialAndParallelJobs_VerifyOrderAndWorkerOverlap)] = new[]
            {
                ClockCalibrationCaseId,
            },
            [nameof(GcProbe_ZeroAllocAndIntentionalSingleAllocNegatives_DetectEveryPhase)] = new[]
            {
                GcZeroAndSingleCaseId,
                InjectAirStepCaseId,
                InjectDestructionApplyCaseId,
                InjectGroundStepCaseId,
                InjectPostDrainCollectCaseId,
                InjectSurfaceStepCaseId,
                InjectTransformSyncCaseId,
                InjectWarmupCaseId,
                GcMutationAndRayCaseId,
                GcSoSmallMutDisFwdCaseId,
                GcSoSmallMutDisRevCaseId,
                GcSoSmallMutEnFwdCaseId,
                GcSoSmallMutEnRevCaseId,
                GcSoSmallNormalDisFwdCaseId,
                GcSoSmallNormalDisRevCaseId,
                GcSoSmallNormalEnFwdCaseId,
                GcSoSmallNormalEnRevCaseId,
                GcSoSmallNormalUnloadedCaseId,
            },
            [nameof(PenetrationAndDeadlockOracle_PositiveAndNegativeControls_MatchExactContract)] = new[]
            {
                EtaOracleCaseId,
            },
            [nameof(MemoryPeakOracle_TransientSpikeAndBorrowAccounting_DetectViolations)] = new[]
            {
                NativeAllocatorCaseId,
            },
            [nameof(CurrentMainDiagnostic_LegacyDestructionBoxAndEnvUnspecified_RecordedAsFailure)] = new[]
            {
                LegacyBox8Is12CaseId,
                MainDiagnosticsCaseId,
            },
        };

        internal static string[] GetExpectedCaseIds(string testMethodName)
        {
            if (!_expectedCaseMap.TryGetValue(testMethodName, out var ids))
            {
                throw new ArgumentException($"Unknown M verification test method '{testMethodName}'.");
            }

            return ids;
        }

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
            var expectedCases = GetExpectedCaseIds(methodName);
            Assert.Fail(
                $"F-reopen skeleton: CrowdMeasurementVerificationTests.{methodName} "
                    + $"({expectedCases.Length} frozen cases) requires M-core, M-hooks, and M-trace connection."
            );
        }
    }
}
