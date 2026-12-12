using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    // Frozen F-reopen test skeleton for K-validation.
    // All entry points fail explicitly until M acceptance and K-volume/K-execution/K-validation are implemented.
    [Category("CrowdFoundationIntegration")]
    public sealed class CrowdFoundationIntegrationTests
    {
        public const string BoundsAndRollbackCaseId =
            "K.foundation.256x64x256m.0p75m.T2.0-0-0.4g.normal.off.auto.bounds_rollback.foundation";
        public const string BorrowAndMutationCaseId =
            "K.foundation.256x64x256m.1p00m.T1.32-32-32.4g.normal.off.auto.borrow_mutation.foundation";
        public const string DerivedAndConsumptionCaseId =
            "K.foundation.256x64x256m.1p00m.T1.32-32-32.4g.normal.off.auto.derived_consumption.foundation";
        public const string LeasesAndOverlapCaseId =
            "K.foundation.256x64x256m.1p00m.T1.600-250-150.4g.normal.off.auto.leases_overlap.foundation";
        public const string AllocationLifetimeCaseId =
            "K.foundation.256x64x256m.1p00m.T1.600-250-150.4g.normal.off.auto.alloc_lifetime.foundation";
        public const string GoalsAndSyncCaseId =
            "K.foundation.256x64x256m.1p00m.T1.64-64-64.16g.normal.off.auto.goals_sync.foundation";

        private static readonly Dictionary<string, string[]> _expectedCaseMap = new Dictionary<string, string[]>(
            StringComparer.Ordinal
        )
        {
            [nameof(BoundsAndRollback)] = new[] { BoundsAndRollbackCaseId },
            [nameof(BorrowAndMutation)] = new[] { BorrowAndMutationCaseId },
            [nameof(DerivedAndConsumption)] = new[] { DerivedAndConsumptionCaseId },
            [nameof(LeasesAndOverlap)] = new[] { LeasesAndOverlapCaseId },
            [nameof(AllocationLifetime)] = new[] { AllocationLifetimeCaseId },
            [nameof(GoalsAndSync)] = new[] { GoalsAndSyncCaseId },
        };

        internal static string[] GetExpectedCaseIds(string testMethodName)
        {
            if (!_expectedCaseMap.TryGetValue(testMethodName, out var ids))
            {
                throw new ArgumentException($"Unknown K-validation test method '{testMethodName}'.");
            }

            return ids;
        }

        [UnityTest]
        public IEnumerator BoundsAndRollback()
        {
            AssertNotConnected(nameof(BoundsAndRollback), BoundsAndRollbackCaseId);
            yield break;
        }

        [UnityTest]
        public IEnumerator BorrowAndMutation()
        {
            AssertNotConnected(nameof(BorrowAndMutation), BorrowAndMutationCaseId);
            yield break;
        }

        [UnityTest]
        public IEnumerator DerivedAndConsumption()
        {
            AssertNotConnected(nameof(DerivedAndConsumption), DerivedAndConsumptionCaseId);
            yield break;
        }

        [UnityTest]
        public IEnumerator LeasesAndOverlap()
        {
            AssertNotConnected(nameof(LeasesAndOverlap), LeasesAndOverlapCaseId);
            yield break;
        }

        [UnityTest]
        public IEnumerator AllocationLifetime()
        {
            AssertNotConnected(nameof(AllocationLifetime), AllocationLifetimeCaseId);
            yield break;
        }

        [UnityTest]
        public IEnumerator GoalsAndSync()
        {
            AssertNotConnected(nameof(GoalsAndSync), GoalsAndSyncCaseId);
            yield break;
        }

        private static void AssertNotConnected(string methodName, string caseId)
        {
            Assert.Fail(
                $"F-reopen skeleton: CrowdFoundationIntegrationTests.{methodName} ({caseId}) is not connected yet. "
                    + "Requires external M acceptance and K-volume/K-execution/K-validation implementation."
            );
        }
    }
}
