using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    // Frozen F-reopen test skeleton for K-validation.
    // All entry points fail explicitly until M acceptance and K-volume/K-execution/K-validation are implemented.
    [Category("CrowdFoundationIntegration")]
    public sealed class CrowdFoundationIntegrationTests
    {
        [UnityTest]
        public IEnumerator BoundsAndRollback()
        {
            AssertNotConnected(nameof(BoundsAndRollback));
            yield break;
        }

        [UnityTest]
        public IEnumerator BorrowAndMutation()
        {
            AssertNotConnected(nameof(BorrowAndMutation));
            yield break;
        }

        [UnityTest]
        public IEnumerator DerivedAndConsumption()
        {
            AssertNotConnected(nameof(DerivedAndConsumption));
            yield break;
        }

        [UnityTest]
        public IEnumerator LeasesAndOverlap()
        {
            AssertNotConnected(nameof(LeasesAndOverlap));
            yield break;
        }

        [UnityTest]
        public IEnumerator AllocationLifetime()
        {
            AssertNotConnected(nameof(AllocationLifetime));
            yield break;
        }

        [UnityTest]
        public IEnumerator GoalsAndSync()
        {
            AssertNotConnected(nameof(GoalsAndSync));
            yield break;
        }

        private static void AssertNotConnected(string methodName)
        {
            var contract = CrowdGateContract.LoadFromEnvironment();
            var fullName = typeof(CrowdFoundationIntegrationTests).FullName + "." + methodName;
            var ids = contract.GetPlannedCaseIdsForTest(fullName);
            Assert.Fail($"F-reopen skeleton: {fullName} ({ids.Length} frozen cases) is not connected.");
        }
    }
}
