using System;
using System.Collections;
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

        [UnityTest]
        public IEnumerator W0_7_ConditionalGroundBitSlabDiagnostic()
        {
            AssertNotConnected(nameof(W0_7_ConditionalGroundBitSlabDiagnostic));
            yield break;
        }

        private static void AssertNotConnected(string methodName)
        {
            var contract = CrowdGateContract.LoadFromEnvironment();
            var fullName = typeof(CrowdIntegratedGateTests).FullName + "." + methodName;
            var ids = contract.GetPlannedCaseIdsForTest(fullName);
            Assert.Fail($"F-reopen skeleton: {fullName} ({ids.Length} frozen cases) is not connected.");
        }
    }
}
