using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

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
        public ComparedSourceRule(StateSourceKey source, ImmutableArray<string> fields)
        {
            if (source.IsDefault)
            {
                throw new ArgumentException("A compared source rule requires a non-default source key.", nameof(source));
            }

            ComparedNodeRule.ValidateSortedUniquePaths(fields, nameof(fields));
            Source = source;
            Fields = fields;
        }

        public StateSourceKey Source { get; }

        public ImmutableArray<string> Fields { get; }

        public bool Equals(ComparedSourceRule? other) => other != null && Source.Equals(other.Source) && ComparedNodeRule.SequenceEquals(Fields, other.Fields);

        public override bool Equals(object? obj) => Equals(obj as ComparedSourceRule);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Source.GetHashCode(), ComparedNodeRule.SequenceHash(Fields));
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

        public ReplayComparisonProfile(ReplayComparisonProfileRef reference, ViewContractRef recordView, string scope, RedactionPolicyId redactionPolicy, string nodeMatching, ImmutableArray<ComparedNodeRule> nodeRules, ImmutableArray<ComparedSourceRule> sourceRules, ImmutableArray<ItemKeyRule> itemKeyRules, ImmutableArray<CollectionRule> collectionRules, ImmutableArray<NormalizationRule> normalizationRules, bool requireCompleteForScope, ImmutableArray<ExtensionPolicy> extensionPolicies, ImmutableArray<ContractVersion> projectableFromVersions)
        {
            if (reference.IsDefault)
            {
                throw new ArgumentException("A profile requires a non-default reference.", nameof(reference));
            }

            if (recordView.IsDefault)
            {
                throw new ArgumentException("A profile requires a non-default record view.", nameof(recordView));
            }

            if (redactionPolicy.IsDefault)
            {
                throw new ArgumentException("A profile requires a non-default redaction policy.", nameof(redactionPolicy));
            }

            Reference = reference;
            RecordView = recordView;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            RedactionPolicy = redactionPolicy;
            NodeMatching = ContractGrammar.ValidateCode(nodeMatching, nameof(nodeMatching));
            NodeRules = ValidateRuleOrder(nodeRules, nameof(nodeRules));
            SourceRules = ValidateSourceOrder(sourceRules, nameof(sourceRules));
            ItemKeyRules = ValidateItemKeyOrder(itemKeyRules, nameof(itemKeyRules));
            CollectionRules = ValidateCollectionOrder(collectionRules, nameof(collectionRules));
            NormalizationRules = ValidateNormalizationOrder(normalizationRules, nameof(normalizationRules));
            RequireCompleteForScope = requireCompleteForScope;
            ExtensionPolicies = ValidateExtensionOrder(extensionPolicies, nameof(extensionPolicies));
            for (var index = 0; index < projectableFromVersions.Length; index++)
            {
                var version = projectableFromVersions[index];
                var isOlder = version.Major < reference.Version.Major || (version.Major == reference.Version.Major && version.Minor < reference.Version.Minor);
                if (!isOlder)
                {
                    throw new ArgumentException("Projectable versions must be strictly older than the profile's own version.", nameof(projectableFromVersions));
                }

                if (index > 0)
                {
                    var previous = projectableFromVersions[index - 1];
                    var ascending = previous.Major < version.Major || (previous.Major == version.Major && previous.Minor < version.Minor);
                    if (!ascending)
                    {
                        throw new ArgumentException("Projectable versions must be ascending and unique.", nameof(projectableFromVersions));
                    }
                }
            }

            ProjectableFromVersions = projectableFromVersions;
        }

        public ReplayComparisonProfileRef Reference { get; }

        public ViewContractRef RecordView { get; }

        public string Scope { get; }

        public RedactionPolicyId RedactionPolicy { get; }

        public string NodeMatching { get; }

        public ImmutableArray<ComparedNodeRule> NodeRules { get; }

        public ImmutableArray<ComparedSourceRule> SourceRules { get; }

        public ImmutableArray<ItemKeyRule> ItemKeyRules { get; }

        public ImmutableArray<CollectionRule> CollectionRules { get; }

        public ImmutableArray<NormalizationRule> NormalizationRules { get; }

        public bool RequireCompleteForScope { get; }

        public ImmutableArray<ExtensionPolicy> ExtensionPolicies { get; }

        public ImmutableArray<ContractVersion> ProjectableFromVersions { get; }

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
                if (string.CompareOrdinal(rules[index - 1].Source.Value, rules[index].Source.Value) >= 0)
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
