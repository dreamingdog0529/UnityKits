using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    // プロファイル解決の答えは比較結果とは別にする。解決できたことは、状態の比較がEqualと答えたこととは違うため
    public sealed class ProfileResolution
    {
        private ProfileResolution(ReplayComparisonProfile? effective, OutcomeReason? incomparableReason)
        {
            Effective = effective;
            IncomparableReason = incomparableReason;
        }

        public bool IsResolved => Effective != null;

        public ReplayComparisonProfile? Effective { get; }

        public OutcomeReason? IncomparableReason { get; }

        internal static ProfileResolution Resolved(ReplayComparisonProfile effective) => new ProfileResolution(effective, null);

        internal static ProfileResolution Incomparable(OutcomeReason reason) => new ProfileResolution(null, reason);
    }

    public static class ProfileResolver
    {
        public static ProfileResolution Resolve(ReplayComparisonProfile recorded, ReplayComparisonProfile supported, ComparisonVocabulary vocabulary)
        {
            if (recorded == null)
            {
                throw new ArgumentNullException(nameof(recorded));
            }

            if (supported == null)
            {
                throw new ArgumentNullException(nameof(supported));
            }

            if (vocabulary == null)
            {
                throw new ArgumentNullException(nameof(vocabulary));
            }

            if (!recorded.Reference.Id.Equals(supported.Reference.Id))
            {
                return ProfileResolution.Incomparable(OutcomeReason.UnsupportedProfileVersion);
            }

            if (recorded.Reference.Version.Equals(supported.Reference.Version))
            {
                return ProfileResolution.Resolved(recorded);
            }

            var declared = false;
            for (var index = 0; index < supported.ProjectableFromVersions.Length; index++)
            {
                if (supported.ProjectableFromVersions[index].Equals(recorded.Reference.Version))
                {
                    declared = true;
                    break;
                }
            }

            if (!declared)
            {
                return ProfileResolution.Incomparable(OutcomeReason.UnsupportedProfileVersion);
            }

            if (!vocabulary.TryGetMigration(recorded.Reference, out var migration))
            {
                return ProfileResolution.Incomparable(OutcomeReason.MissingMigration);
            }

            var projected = migration.Project(recorded);
            if (projected == null || !projected.Reference.Equals(supported.Reference))
            {
                return ProfileResolution.Incomparable(OutcomeReason.MissingMigration);
            }

            return ProfileResolution.Resolved(projected);
        }
    }
}
