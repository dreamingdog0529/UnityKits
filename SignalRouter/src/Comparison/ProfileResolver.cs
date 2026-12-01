using System;
using SignalRouter.Contracts;

namespace SignalRouter.Comparison
{
    /// <summary>
    /// プロファイル解決の答えです。有効なドキュメントか、それが存在しない理由を表す
    /// Incomparable の理由のどちらかを持ちます。わざと比較結果とは別にしています。
    /// 解決できたことは、状態の比較が Equal と答えたこととは違うからです。
    /// </summary>
    public sealed class ProfileResolution
    {
        private ProfileResolution(
            ReplayComparisonProfile? effective,
            IncomparableReason? incomparableReason
        )
        {
            Effective = effective;
            IncomparableReason = incomparableReason;
        }

        public bool IsResolved => Effective != null;

        public ReplayComparisonProfile? Effective { get; }

        public IncomparableReason? IncomparableReason { get; }

        internal static ProfileResolution Resolved(ReplayComparisonProfile effective) =>
            new ProfileResolution(effective, null);

        internal static ProfileResolution Incomparable(IncomparableReason reason) =>
            new ProfileResolution(null, reason);
    }

    public static class ProfileResolver
    {
        public static ProfileResolution Resolve(
            ReplayComparisonProfile recorded,
            ReplayComparisonProfile supported,
            ComparisonVocabulary vocabulary
        )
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
                return ProfileResolution.Incomparable(IncomparableReason.UnsupportedProfileVersion);
            }

            if (recorded.Reference.Version.Equals(supported.Reference.Version))
            {
                return ProfileResolution.Resolved(recorded);
            }

            // 移行できるのは、射影可能と宣言された古いバージョンだけです。
            // それ以外、つまり新しいものや、古くても宣言されていないものは、
            // そのまま未対応として扱います。
            var declared = false;
            for (var index = 0; index < supported.ProjectableFromVersions.Count; index++)
            {
                if (supported.ProjectableFromVersions[index].Equals(recorded.Reference.Version))
                {
                    declared = true;
                    break;
                }
            }

            if (!declared)
            {
                return ProfileResolution.Incomparable(IncomparableReason.UnsupportedProfileVersion);
            }

            if (!vocabulary.TryGetMigration(recorded.Reference, out var migration))
            {
                // 射影可能とは宣言されているのに射影が登録されていません。
                // 共通の比較プロファイルが存在しない状態です (guarantees.md §3.5)。
                return ProfileResolution.Incomparable(IncomparableReason.MissingMigration);
            }

            var projected = migration.Project(recorded);
            if (projected == null || !projected.Reference.Equals(supported.Reference))
            {
                // 違うバージョンを返す射影は登録側のバグです。同じく正直に
                // 断る形で表に出します。推測でごまかすことはしません。
                return ProfileResolution.Incomparable(IncomparableReason.MissingMigration);
            }

            return ProfileResolution.Resolved(projected);
        }
    }
}
