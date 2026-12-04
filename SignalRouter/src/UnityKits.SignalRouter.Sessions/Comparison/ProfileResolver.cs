using System;
using System.Collections.Generic;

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
        public static ProfileResolution Resolve(ReplayComparisonProfile recorded, ReplayComparisonProfile supported, IEnumerable<IProfileMigration>? migrations = null)
        {
            if (recorded == null)
            {
                throw new ArgumentNullException(nameof(recorded));
            }

            if (supported == null)
            {
                throw new ArgumentNullException(nameof(supported));
            }

            if (!string.Equals(recorded.ProfileId, supported.ProfileId, StringComparison.Ordinal))
            {
                return ProfileResolution.Incomparable(OutcomeReason.UnsupportedProfileVersion);
            }

            if (string.Equals(recorded.Version, supported.Version, StringComparison.Ordinal))
            {
                return ProfileResolution.Resolved(recorded);
            }

            var declared = false;
            for (var index = 0; index < supported.ProjectableFromVersions.Length; index++)
            {
                if (string.Equals(supported.ProjectableFromVersions[index], recorded.Version, StringComparison.Ordinal))
                {
                    declared = true;
                    break;
                }
            }

            if (!declared)
            {
                return ProfileResolution.Incomparable(OutcomeReason.UnsupportedProfileVersion);
            }

            IProfileMigration? migration = null;
            if (migrations != null)
            {
                foreach (var candidate in migrations)
                {
                    if (string.Equals(candidate.SourceProfileId, recorded.ProfileId, StringComparison.Ordinal) && string.Equals(candidate.SourceVersion, recorded.Version, StringComparison.Ordinal))
                    {
                        migration = candidate;
                        break;
                    }
                }
            }

            if (migration == null)
            {
                return ProfileResolution.Incomparable(OutcomeReason.MissingMigration);
            }

            var projected = migration.Project(recorded);
            if (projected == null || !string.Equals(projected.ProfileId, supported.ProfileId, StringComparison.Ordinal) || !string.Equals(projected.Version, supported.Version, StringComparison.Ordinal))
            {
                return ProfileResolution.Incomparable(OutcomeReason.MissingMigration);
            }

            return ProfileResolution.Resolved(projected);
        }
    }
}
