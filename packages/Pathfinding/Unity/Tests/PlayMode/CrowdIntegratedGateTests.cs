using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    // Frozen F-reopen integrated gate test skeleton fixing exact test full names,
    // comparison-group splits for Test Framework 1.8.0 timeout discipline, fixed inputs,
    // and expected evidence sets. All entry points fail explicitly until M-trace/K/I connect real execution.
    [Category("CrowdIntegratedGates")]
    public sealed class CrowdIntegratedGateTests
    {
        public const string OutputDirEnvVar = "CROWD_INTEGRATED_OUTPUT_DIR";
        public const int DestructionGoalPriorityBase = 200;
        public const int GoalIdRankBase = 100;
        public const int GoalIdRankStride = 17;
        public const float FootholdDropStartHeightMeters = 48.0f;

        internal static readonly int3 StandardDestructionStartChunk = new int3(6, 1, 6);
        internal static readonly int3 Destruction1ChunkSpan = new int3(1, 1, 1);
        internal static readonly int3 Destruction4ChunkSpan = new int3(2, 1, 2);
        internal static readonly int3 Destruction8ChunkSpan = new int3(2, 2, 2);
        internal static readonly int3 Destruction16ChunkSpan = new int3(4, 1, 4);

        internal static readonly string[] RequiredEvidenceTypes =
        {
            "native_trace_bin",
            "nunit_xml",
            "profiler_raw",
            "raw_json",
            "reextract_json",
            "unity_log",
        };

        internal static readonly string[] RegisteredTestMethodNames =
        {
            nameof(G1_MemoryTiersAndLruStability_StayWithinCapsAndLowEvictionRate),
            nameof(G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery),
            nameof(G2_FootholdDropAndAirBlockage_MeetBoundaryAndSafetyControls),
            nameof(G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets),
            nameof(G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets),
            nameof(G4_Tier1_1000Agents_MultiGoalAndOptInPairs),
            nameof(G4_Tier2_1000Agents_MultiGoalAndOptInPairs),
            nameof(G4_Tier1_3000Agents_MultiGoalAndOptInPairs),
            nameof(G4_Tier2_3000Agents_MultiGoalAndOptInPairs),
            nameof(G4_Air450_Aperture_FourAndSixteenMovingGoals),
        };

        private static readonly Dictionary<string, int> _expectedCaseCounts = new Dictionary<string, int>(
            StringComparer.Ordinal
        )
        {
            [nameof(G1_MemoryTiersAndLruStability_StayWithinCapsAndLowEvictionRate)] = 10,
            [nameof(G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery)] = 24,
            [nameof(G2_FootholdDropAndAirBlockage_MeetBoundaryAndSafetyControls)] = 48,
            [nameof(G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets)] = 14,
            [nameof(G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets)] = 30,
            [nameof(G4_Tier1_1000Agents_MultiGoalAndOptInPairs)] = 48,
            [nameof(G4_Tier2_1000Agents_MultiGoalAndOptInPairs)] = 48,
            [nameof(G4_Tier1_3000Agents_MultiGoalAndOptInPairs)] = 24,
            [nameof(G4_Tier2_3000Agents_MultiGoalAndOptInPairs)] = 24,
            [nameof(G4_Air450_Aperture_FourAndSixteenMovingGoals)] = 4,
        };

        internal static string GetFullTestName(string methodName) =>
            $"{typeof(CrowdIntegratedGateTests).FullName}.{methodName}";

        internal static int GetExpectedCaseCount(string methodName)
        {
            if (!_expectedCaseCounts.TryGetValue(methodName, out var count))
            {
                throw new ArgumentException($"Unknown CrowdIntegratedGateTests method '{methodName}'.");
            }

            return count;
        }

        internal static int ComputeDirectGoalIdForRank(int oneBasedRank)
        {
            if (oneBasedRank < 1 || oneBasedRank > 16)
            {
                throw new ArgumentOutOfRangeException(nameof(oneBasedRank), "Rank must be in [1, 16].");
            }

            return GoalIdRankBase + (GoalIdRankStride * oneBasedRank);
        }

        internal static byte ComputeGoalPriorityForRank(int oneBasedRank)
        {
            if (oneBasedRank < 1 || oneBasedRank > 16)
            {
                throw new ArgumentOutOfRangeException(nameof(oneBasedRank), "Rank must be in [1, 16].");
            }

            return (byte)(DestructionGoalPriorityBase - oneBasedRank);
        }

        [UnityTest]
        public IEnumerator G1_MemoryTiersAndLruStability_StayWithinCapsAndLowEvictionRate()
        {
            AssertNotConnected(nameof(G1_MemoryTiersAndLruStability_StayWithinCapsAndLowEvictionRate));
            yield break;
        }

        [UnityTest]
        public IEnumerator G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery()
        {
            AssertNotConnected(nameof(G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery));
            yield break;
        }

        [UnityTest]
        public IEnumerator G2_FootholdDropAndAirBlockage_MeetBoundaryAndSafetyControls()
        {
            AssertNotConnected(nameof(G2_FootholdDropAndAirBlockage_MeetBoundaryAndSafetyControls));
            yield break;
        }

        [UnityTest]
        public IEnumerator G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets()
        {
            AssertNotConnected(nameof(G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets()
        {
            AssertNotConnected(nameof(G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_Tier1_1000Agents_MultiGoalAndOptInPairs()
        {
            AssertNotConnected(nameof(G4_Tier1_1000Agents_MultiGoalAndOptInPairs));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_Tier2_1000Agents_MultiGoalAndOptInPairs()
        {
            AssertNotConnected(nameof(G4_Tier2_1000Agents_MultiGoalAndOptInPairs));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_Tier1_3000Agents_MultiGoalAndOptInPairs()
        {
            AssertNotConnected(nameof(G4_Tier1_3000Agents_MultiGoalAndOptInPairs));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_Tier2_3000Agents_MultiGoalAndOptInPairs()
        {
            AssertNotConnected(nameof(G4_Tier2_3000Agents_MultiGoalAndOptInPairs));
            yield break;
        }

        [UnityTest]
        public IEnumerator G4_Air450_Aperture_FourAndSixteenMovingGoals()
        {
            AssertNotConnected(nameof(G4_Air450_Aperture_FourAndSixteenMovingGoals));
            yield break;
        }

        private static void AssertNotConnected(string methodName)
        {
            var fullName = GetFullTestName(methodName);
            var expectedCount = GetExpectedCaseCount(methodName);
            Assert.Fail(
                $"F-reopen skeleton: {fullName} ({expectedCount} frozen cases) is not connected yet. "
                    + "Requires M-trace real-frame harness, external M acceptance, K foundation, and I integration."
            );
        }
    }
}
