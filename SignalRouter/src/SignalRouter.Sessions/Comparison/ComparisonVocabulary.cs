using System;
using System.Collections.Generic;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public interface IValueNormalizer
    {
        FieldValue Normalize(FieldValue value);
    }

    public interface IProfileMigration
    {
        ReplayComparisonProfile Project(ReplayComparisonProfile recorded);
    }

    public sealed class ComparisonVocabulary
    {
        private sealed class IdentityNormalizer : IValueNormalizer
        {
            public FieldValue Normalize(FieldValue value) => value;
        }

        private readonly Dictionary<string, IValueNormalizer> _normalizers = new Dictionary<string, IValueNormalizer>(StringComparer.Ordinal);

        private readonly Dictionary<ReplayComparisonProfileRef, IProfileMigration> _migrations = new Dictionary<ReplayComparisonProfileRef, IProfileMigration>();

        public ComparisonVocabulary()
        {
            _normalizers.Add(NormalizationRule.Identity, new IdentityNormalizer());
        }

        public void RegisterNormalizer(string code, IValueNormalizer normalizer)
        {
            ContractGrammar.ValidateCode(code, nameof(code));
            if (normalizer == null)
            {
                throw new ArgumentNullException(nameof(normalizer));
            }

            // 正規化は追加だけにする。置き換えると記録された比較の意味が変わってしまうため
            _normalizers.Add(code, normalizer);
        }

        public void RegisterMigration(ReplayComparisonProfileRef recordedVersion, IProfileMigration migration)
        {
            if (recordedVersion.IsDefault)
            {
                throw new ArgumentException("A migration requires a non-default recorded version.", nameof(recordedVersion));
            }

            if (migration == null)
            {
                throw new ArgumentNullException(nameof(migration));
            }

            _migrations.Add(recordedVersion, migration);
        }

        public bool TryGetNormalizer(string code, out IValueNormalizer normalizer)
        {
            if (_normalizers.TryGetValue(code, out var found))
            {
                normalizer = found;
                return true;
            }

            normalizer = null!;
            return false;
        }

        public bool TryGetMigration(ReplayComparisonProfileRef recordedVersion, out IProfileMigration migration)
        {
            if (_migrations.TryGetValue(recordedVersion, out var found))
            {
                migration = found;
                return true;
            }

            migration = null!;
            return false;
        }
    }
}
