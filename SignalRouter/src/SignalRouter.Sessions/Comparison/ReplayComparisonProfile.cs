using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public enum CollectionComparison
    {
        Ordered = 0,
        Set = 1,
        Multiset = 2,
    }

    public sealed class ComparedNodeRule : IEquatable<ComparedNodeRule>
    {
        public ComparedNodeRule(string roleCode, ImmutableArray<string> fields)
        {
            RoleCode = ContractGrammar.ValidateCode(roleCode, nameof(roleCode));
            ValidateSortedUniquePaths(fields, nameof(fields));
            Fields = fields;
        }

        public string RoleCode { get; }

        public ImmutableArray<string> Fields { get; }

        public bool Equals(ComparedNodeRule? other) => other != null && string.Equals(RoleCode, other.RoleCode, StringComparison.Ordinal) && SequenceEquals(Fields, other.Fields);

        public override bool Equals(object? obj) => Equals(obj as ComparedNodeRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(RoleCode), SequenceHash(Fields));

        internal static void ValidateSortedUniquePaths(ImmutableArray<string> values, string parameterName)
        {
            for (var index = 0; index < values.Length; index++)
            {
                _ = new FieldPath(values[index]);
                if (index > 0)
                {
                    var comparison = string.CompareOrdinal(values[index - 1], values[index]);
                    if (comparison >= 0)
                    {
                        throw new ArgumentException("Entries must be ordinal-sorted and unique.", parameterName);
                    }
                }
            }
        }

        internal static bool SequenceEquals(ImmutableArray<string> left, ImmutableArray<string> right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (var index = 0; index < left.Length; index++)
            {
                if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        internal static int SequenceHash(ImmutableArray<string> values)
        {
            var hash = values.Length;
            for (var index = 0; index < values.Length; index++)
            {
                hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(values[index]));
            }

            return hash;
        }
    }

    public sealed class ComparedSourceRule : IEquatable<ComparedSourceRule>
    {
        public ComparedSourceRule(string source, ImmutableArray<string> fields)
        {
            Source = ContractGrammar.ValidateIdentifier(source, nameof(source));
            ComparedNodeRule.ValidateSortedUniquePaths(fields, nameof(fields));
            Fields = fields;
        }

        public string Source { get; }

        public ImmutableArray<string> Fields { get; }

        public bool Equals(ComparedSourceRule? other) => other != null && string.Equals(Source, other.Source, StringComparison.Ordinal) && ComparedNodeRule.SequenceEquals(Fields, other.Fields);

        public override bool Equals(object? obj) => Equals(obj as ComparedSourceRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Source), ComparedNodeRule.SequenceHash(Fields));
    }

    public sealed class ItemKeyRule : IEquatable<ItemKeyRule>
    {
        public ItemKeyRule(string collectionPath, string keyField)
        {
            _ = new FieldPath(collectionPath);
            _ = new FieldPath(keyField);
            CollectionPath = collectionPath;
            KeyField = keyField;
        }

        public string CollectionPath { get; }

        public string KeyField { get; }

        public bool Equals(ItemKeyRule? other) => other != null && string.Equals(CollectionPath, other.CollectionPath, StringComparison.Ordinal) && string.Equals(KeyField, other.KeyField, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as ItemKeyRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(CollectionPath), StringComparer.Ordinal.GetHashCode(KeyField));
    }

    public sealed class CollectionRule : IEquatable<CollectionRule>
    {
        public CollectionRule(string fieldPath, CollectionComparison comparison)
        {
            _ = new FieldPath(fieldPath);
            FieldPath = fieldPath;
            if (comparison < CollectionComparison.Ordered || comparison > CollectionComparison.Multiset)
            {
                throw new ArgumentOutOfRangeException(nameof(comparison));
            }

            Comparison = comparison;
        }

        public string FieldPath { get; }

        public CollectionComparison Comparison { get; }

        public bool Equals(CollectionRule? other) => other != null && string.Equals(FieldPath, other.FieldPath, StringComparison.Ordinal) && Comparison == other.Comparison;

        public override bool Equals(object? obj) => Equals(obj as CollectionRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(FieldPath), (int)Comparison);
    }

    public sealed class NormalizationRule : IEquatable<NormalizationRule>
    {
        public const string Identity = "Identity";

        public NormalizationRule(string fieldPath, string normalizerCode)
        {
            _ = new FieldPath(fieldPath);
            FieldPath = fieldPath;
            NormalizerCode = ContractGrammar.ValidateCode(normalizerCode, nameof(normalizerCode));
        }

        public string FieldPath { get; }

        public string NormalizerCode { get; }

        public bool Equals(NormalizationRule? other) => other != null && string.Equals(FieldPath, other.FieldPath, StringComparison.Ordinal) && string.Equals(NormalizerCode, other.NormalizerCode, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as NormalizationRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(FieldPath), StringComparer.Ordinal.GetHashCode(NormalizerCode));
    }

    public sealed class ExtensionPolicy : IEquatable<ExtensionPolicy>
    {
        public ExtensionPolicy(string extensionId, bool mandatory)
        {
            ExtensionId = ContractGrammar.ValidateIdentifier(extensionId, nameof(extensionId));
            Mandatory = mandatory;
        }

        public string ExtensionId { get; }

        public bool Mandatory { get; }

        public bool Equals(ExtensionPolicy? other) => other != null && string.Equals(ExtensionId, other.ExtensionId, StringComparison.Ordinal) && Mandatory == other.Mandatory;

        public override bool Equals(object? obj) => Equals(obj as ExtensionPolicy);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(ExtensionId), Mandatory ? 1 : 0);
    }

    public sealed class ReplayComparisonProfile
    {
        public const string MatchByAuthorKey = "AuthorKey";

        public static ReplayComparisonProfile Default { get; } =
            new ReplayComparisonProfile(
                RecordingOpenRequest.DefaultProfileId,
                ContractGrammar.DefaultVersion,
                RecordingOpenRequest.DefaultRecordViewId,
                ContractGrammar.DefaultVersion,
                ViewContractDescriptor.RootScope,
                RedactionOptions.DefaultPolicyId,
                MatchByAuthorKey,
                ImmutableArray<ComparedNodeRule>.Empty,
                ImmutableArray<ComparedSourceRule>.Empty,
                ImmutableArray<ItemKeyRule>.Empty,
                ImmutableArray<CollectionRule>.Empty,
                ImmutableArray<NormalizationRule>.Empty,
                requireCompleteForScope: false,
                ImmutableArray<ExtensionPolicy>.Empty,
                ImmutableArray<string>.Empty
            );

        public ReplayComparisonProfile(
            string profileId,
            string version,
            string recordViewId,
            string recordViewVersion,
            string scope,
            string redactionPolicyId,
            string nodeMatching,
            ImmutableArray<ComparedNodeRule> nodeRules,
            ImmutableArray<ComparedSourceRule> sourceRules,
            ImmutableArray<ItemKeyRule> itemKeyRules,
            ImmutableArray<CollectionRule> collectionRules,
            ImmutableArray<NormalizationRule> normalizationRules,
            bool requireCompleteForScope,
            ImmutableArray<ExtensionPolicy> extensionPolicies,
            ImmutableArray<string> projectableFromVersions
        )
        {
            ProfileId = ContractGrammar.ValidateIdentifier(profileId, nameof(profileId));
            Version = ContractGrammar.ValidateVersion(version, nameof(version));
            RecordViewId = ContractGrammar.ValidateIdentifier(recordViewId, nameof(recordViewId));
            RecordViewVersion = ContractGrammar.ValidateVersion(recordViewVersion, nameof(recordViewVersion));
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            RedactionPolicyId = ContractGrammar.ValidateIdentifier(redactionPolicyId, nameof(redactionPolicyId));
            NodeMatching = ContractGrammar.ValidateCode(nodeMatching, nameof(nodeMatching));
            NodeRules = ValidateRuleOrder(nodeRules.IsDefault ? ImmutableArray<ComparedNodeRule>.Empty : nodeRules, nameof(nodeRules));
            SourceRules = ValidateSourceOrder(sourceRules.IsDefault ? ImmutableArray<ComparedSourceRule>.Empty : sourceRules, nameof(sourceRules));
            ItemKeyRules = ValidateItemKeyOrder(itemKeyRules.IsDefault ? ImmutableArray<ItemKeyRule>.Empty : itemKeyRules, nameof(itemKeyRules));
            CollectionRules = ValidateCollectionOrder(collectionRules.IsDefault ? ImmutableArray<CollectionRule>.Empty : collectionRules, nameof(collectionRules));
            NormalizationRules = ValidateNormalizationOrder(normalizationRules.IsDefault ? ImmutableArray<NormalizationRule>.Empty : normalizationRules, nameof(normalizationRules));
            RequireCompleteForScope = requireCompleteForScope;
            ExtensionPolicies = ValidateExtensionOrder(extensionPolicies.IsDefault ? ImmutableArray<ExtensionPolicy>.Empty : extensionPolicies, nameof(extensionPolicies));

            var normalizedVersions = projectableFromVersions.IsDefault ? ImmutableArray<string>.Empty : projectableFromVersions;
            if (!ContractGrammar.TryParseVersion(Version, out var selfMajor, out var selfMinor))
            {
                throw new ArgumentException("Invalid profile version.", nameof(version));
            }

            var prevMajor = -1;
            var prevMinor = -1;
            for (var index = 0; index < normalizedVersions.Length; index++)
            {
                var candidate = ContractGrammar.ValidateVersion(normalizedVersions[index], nameof(projectableFromVersions));
                if (!ContractGrammar.TryParseVersion(candidate, out var major, out var minor))
                {
                    throw new ArgumentException("Invalid projectable version.", nameof(projectableFromVersions));
                }

                var isOlder = major < selfMajor || (major == selfMajor && minor < selfMinor);
                if (!isOlder)
                {
                    throw new ArgumentException("Projectable versions must be strictly older than the profile's own version.", nameof(projectableFromVersions));
                }

                if (index > 0)
                {
                    var ascending = prevMajor < major || (prevMajor == major && prevMinor < minor);
                    if (!ascending)
                    {
                        throw new ArgumentException("Projectable versions must be ascending and unique.", nameof(projectableFromVersions));
                    }
                }

                prevMajor = major;
                prevMinor = minor;
            }

            ProjectableFromVersions = normalizedVersions;
        }

        public string ProfileId { get; }

        public string Version { get; }

        public string RecordViewId { get; }

        public string RecordViewVersion { get; }

        public string Scope { get; }

        public string RedactionPolicyId { get; }

        public string NodeMatching { get; }

        public ImmutableArray<ComparedNodeRule> NodeRules { get; }

        public ImmutableArray<ComparedSourceRule> SourceRules { get; }

        public ImmutableArray<ItemKeyRule> ItemKeyRules { get; }

        public ImmutableArray<CollectionRule> CollectionRules { get; }

        public ImmutableArray<NormalizationRule> NormalizationRules { get; }

        public bool RequireCompleteForScope { get; }

        public ImmutableArray<ExtensionPolicy> ExtensionPolicies { get; }

        public ImmutableArray<string> ProjectableFromVersions { get; }

        private static ImmutableArray<ComparedNodeRule> ValidateRuleOrder(ImmutableArray<ComparedNodeRule> rules, string parameterName)
        {
            for (var index = 1; index < rules.Length; index++)
            {
                if (string.CompareOrdinal(rules[index - 1].RoleCode, rules[index].RoleCode) >= 0)
                {
                    throw new ArgumentException("Node rules must be ordinal-sorted by role and unique.", parameterName);
                }
            }

            return rules;
        }

        private static ImmutableArray<ComparedSourceRule> ValidateSourceOrder(ImmutableArray<ComparedSourceRule> rules, string parameterName)
        {
            for (var index = 1; index < rules.Length; index++)
            {
                if (string.CompareOrdinal(rules[index - 1].Source, rules[index].Source) >= 0)
                {
                    throw new ArgumentException("Source rules must be ordinal-sorted by key and unique.", parameterName);
                }
            }

            return rules;
        }

        private static ImmutableArray<ItemKeyRule> ValidateItemKeyOrder(ImmutableArray<ItemKeyRule> rules, string parameterName)
        {
            for (var index = 1; index < rules.Length; index++)
            {
                if (string.CompareOrdinal(rules[index - 1].CollectionPath, rules[index].CollectionPath) >= 0)
                {
                    throw new ArgumentException("Item-key rules must be ordinal-sorted by collection path and unique.", parameterName);
                }
            }

            return rules;
        }

        private static ImmutableArray<CollectionRule> ValidateCollectionOrder(ImmutableArray<CollectionRule> rules, string parameterName)
        {
            for (var index = 1; index < rules.Length; index++)
            {
                if (string.CompareOrdinal(rules[index - 1].FieldPath, rules[index].FieldPath) >= 0)
                {
                    throw new ArgumentException("Collection rules must be ordinal-sorted by field path and unique.", parameterName);
                }
            }

            return rules;
        }

        private static ImmutableArray<NormalizationRule> ValidateNormalizationOrder(ImmutableArray<NormalizationRule> rules, string parameterName)
        {
            for (var index = 1; index < rules.Length; index++)
            {
                if (string.CompareOrdinal(rules[index - 1].FieldPath, rules[index].FieldPath) >= 0)
                {
                    throw new ArgumentException("Normalization rules must be ordinal-sorted by field path and unique.", parameterName);
                }
            }

            return rules;
        }

        private static ImmutableArray<ExtensionPolicy> ValidateExtensionOrder(ImmutableArray<ExtensionPolicy> policies, string parameterName)
        {
            for (var index = 1; index < policies.Length; index++)
            {
                if (string.CompareOrdinal(policies[index - 1].ExtensionId, policies[index].ExtensionId) >= 0)
                {
                    throw new ArgumentException("Extension policies must be ordinal-sorted by id and unique.", parameterName);
                }
            }

            return policies;
        }
    }
}
