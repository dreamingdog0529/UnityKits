using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public sealed class SemanticComparator
    {
        private const string StateMismatch = "StateMismatch";
        private const string ValueMismatch = "ValueMismatch";

        private readonly Dictionary<string, IValueNormalizer> _normalizers;

        public SemanticComparator(IEnumerable<IValueNormalizer>? normalizers = null)
        {
            _normalizers = new Dictionary<string, IValueNormalizer>(StringComparer.Ordinal) { [NormalizationRule.Identity] = IdentityNormalizer.Instance };
            if (normalizers != null)
            {
                foreach (var normalizer in normalizers)
                {
                    if (normalizer == null)
                    {
                        throw new ArgumentException("Normalizer entries must not be null.", nameof(normalizers));
                    }

                    _normalizers[normalizer.Code] = normalizer;
                }
            }
        }

        public ComparisonResult CompareState(ObservationSnapshot recorded, ObservationSnapshot actual, ReplayComparisonProfile profile)
        {
            if (recorded == null)
            {
                throw new ArgumentNullException(nameof(recorded));
            }

            if (actual == null)
            {
                throw new ArgumentNullException(nameof(actual));
            }

            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            if (!string.Equals(profile.NodeMatching, ReplayComparisonProfile.MatchByAuthorKey, StringComparison.Ordinal))
            {
                return ComparisonResult.Incomparable(new OutcomeReason("UnsupportedNodeMatching"));
            }

            if (profile.ItemKeyRules.Length > 0 || profile.CollectionRules.Length > 0)
            {
                return ComparisonResult.Incomparable(new OutcomeReason("UnsupportedProfileRule"));
            }

            for (var index = 0; index < profile.NodeRules.Length; index++)
            {
                if (AnyMultiSegment(profile.NodeRules[index].Fields))
                {
                    return ComparisonResult.Incomparable(new OutcomeReason("UnsupportedProfileRule"));
                }
            }

            for (var index = 0; index < profile.SourceRules.Length; index++)
            {
                if (AnyMultiSegment(profile.SourceRules[index].Fields))
                {
                    return ComparisonResult.Incomparable(new OutcomeReason("UnsupportedProfileRule"));
                }
            }

            for (var index = 0; index < profile.ExtensionPolicies.Length; index++)
            {
                if (profile.ExtensionPolicies[index].Mandatory)
                {
                    return ComparisonResult.Incomparable(OutcomeReason.UnknownMandatoryExtension);
                }
            }

            if (!BasisMatchesProfile(recorded.Basis, profile) || !BasisMatchesProfile(actual.Basis, profile) || !string.Equals(recorded.Basis.Domain, actual.Basis.Domain, StringComparison.Ordinal))
            {
                return ComparisonResult.Incomparable(new OutcomeReason("ViewMismatch"));
            }

            CoverageMap? mask = null;
            if (!recorded.Coverage.IsFull || !actual.Coverage.IsFull)
            {
                if (profile.RequireCompleteForScope)
                {
                    return ComparisonResult.Incomparable(OutcomeReason.Incomplete);
                }

                if (!recorded.Coverage.Equals(actual.Coverage))
                {
                    return ComparisonResult.Incomparable(OutcomeReason.Incomplete);
                }

                mask = recorded.Coverage;
            }

            var entries = new List<SemanticDiffEntry>();
            var incomparable = CompareNodes(recorded, actual, profile, mask, entries) ?? CompareSources(recorded, actual, profile, mask, entries);
            if (incomparable.HasValue)
            {
                return ComparisonResult.Incomparable(incomparable.Value);
            }

            return entries.Count == 0 ? ComparisonResult.Equal : ComparisonResult.Diverged(new SemanticDiff(ImmutableArray.CreateRange(entries)));
        }

        private static bool BasisMatchesProfile(ObservationBasis basis, ReplayComparisonProfile profile) =>
            string.Equals(basis.ViewId, profile.RecordViewId, StringComparison.Ordinal)
            && string.Equals(basis.ViewVersion, profile.RecordViewVersion, StringComparison.Ordinal)
            && string.Equals(basis.Scope, profile.Scope, StringComparison.Ordinal);

        private static bool AnyMultiSegment(ImmutableArray<string> fields)
        {
            for (var index = 0; index < fields.Length; index++)
            {
                if (fields[index].Contains('/'))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Masked(CoverageMap? mask, string path) => mask != null && mask.TryGetReason(new FieldPath(path), out _);

        private OutcomeReason? CompareNodes(ObservationSnapshot recorded, ObservationSnapshot actual, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries)
        {
            var left = recorded.Nodes;
            var right = actual.Nodes;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length || rightIndex < right.Length)
            {
                var order =
                    leftIndex >= left.Length ? 1
                    : rightIndex >= right.Length ? -1
                    : string.CompareOrdinal(left[leftIndex].Key, right[rightIndex].Key);
                if (order < 0)
                {
                    if (!Masked(mask, "nodes/" + left[leftIndex].Key))
                    {
                        entries.Add(new SemanticDiffEntry("nodes/" + left[leftIndex].Key, "NodeMissing", "present", "absent"));
                    }

                    leftIndex++;
                }
                else if (order > 0)
                {
                    if (!Masked(mask, "nodes/" + right[rightIndex].Key))
                    {
                        entries.Add(new SemanticDiffEntry("nodes/" + right[rightIndex].Key, "NodeUnexpected", "absent", "present"));
                    }

                    rightIndex++;
                }
                else
                {
                    var incomparable = CompareNode(left[leftIndex], right[rightIndex], profile, mask, entries);
                    if (incomparable != null)
                    {
                        return incomparable;
                    }

                    leftIndex++;
                    rightIndex++;
                }
            }

            return null;
        }

        private OutcomeReason? CompareNode(ObservedNode recorded, ObservedNode actual, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries)
        {
            var prefix = "nodes/" + recorded.Key;
            if (Masked(mask, prefix))
            {
                return null;
            }

            if (!recorded.Role.Equals(actual.Role))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/role", ValueMismatch, recorded.Role.Value, actual.Role.Value));
            }

            if (!string.Equals(recorded.Parent, actual.Parent, StringComparison.Ordinal))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/parent", ValueMismatch, recorded.Parent ?? "none", actual.Parent ?? "none"));
            }

            if (recorded.VisibleChildCount != actual.VisibleChildCount)
            {
                entries.Add(new SemanticDiffEntry(prefix + "/children", "CountMismatch", recorded.VisibleChildCount.ToString(CultureInfo.InvariantCulture), actual.VisibleChildCount.ToString(CultureInfo.InvariantCulture)));
            }

            var rule = FindNodeRule(profile, recorded.Role.Value);
            var incomparable = CompareAttributes(recorded, actual, rule, profile, mask, entries, prefix);
            if (incomparable != null)
            {
                return incomparable;
            }

            CompareCapabilities(recorded, actual, mask, entries, prefix);
            return null;
        }

        private static ComparedNodeRule? FindNodeRule(ReplayComparisonProfile profile, string roleCode)
        {
            for (var index = 0; index < profile.NodeRules.Length; index++)
            {
                if (string.Equals(profile.NodeRules[index].RoleCode, roleCode, StringComparison.Ordinal))
                {
                    return profile.NodeRules[index];
                }
            }

            return null;
        }

        private OutcomeReason? CompareAttributes(ObservedNode recorded, ObservedNode actual, ComparedNodeRule? rule, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries, string prefix)
        {
            var left = recorded.Attributes;
            var right = actual.Attributes;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length || rightIndex < right.Length)
            {
                var order =
                    leftIndex >= left.Length ? 1
                    : rightIndex >= right.Length ? -1
                    : string.CompareOrdinal(left[leftIndex].Name, right[rightIndex].Name);
                ObservedAttribute? leftAttribute = null;
                ObservedAttribute? rightAttribute = null;
                string name;
                if (order <= 0)
                {
                    leftAttribute = left[leftIndex];
                    name = leftAttribute.Name;
                    leftIndex++;
                }
                else
                {
                    name = right[rightIndex].Name;
                }

                if (order >= 0)
                {
                    rightAttribute = right[rightIndex];
                    rightIndex++;
                }

                if (rule != null && !RuleSelects(rule.Fields, name))
                {
                    continue;
                }

                var path = prefix + "/attributes/" + name;
                if (Masked(mask, path))
                {
                    continue;
                }

                var incomparable = CompareFieldStates(
                    path,
                    leftAttribute == null ? FieldState.Absent()
                        : leftAttribute.Redacted ? FieldState.Redacted()
                        : FieldState.Value(leftAttribute.Value),
                    rightAttribute == null ? FieldState.Absent()
                        : rightAttribute.Redacted ? FieldState.Redacted()
                        : FieldState.Value(rightAttribute.Value),
                    profile,
                    entries
                );
                if (incomparable != null)
                {
                    return incomparable;
                }
            }

            return null;
        }

        private static bool RuleSelects(ImmutableArray<string> fields, string name)
        {
            for (var index = 0; index < fields.Length; index++)
            {
                if (string.Equals(fields[index], name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void CompareCapabilities(ObservedNode recorded, ObservedNode actual, CoverageMap? mask, List<SemanticDiffEntry> entries, string prefix)
        {
            var left = recorded.Capabilities;
            var right = actual.Capabilities;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length || rightIndex < right.Length)
            {
                var order =
                    leftIndex >= left.Length ? 1
                    : rightIndex >= right.Length ? -1
                    : ObservedCapability.CompareCanonical(left[leftIndex], right[rightIndex]);
                if (order < 0)
                {
                    AddCapabilityPresence(entries, mask, prefix, left[leftIndex], missing: true);
                    leftIndex++;
                }
                else if (order > 0)
                {
                    AddCapabilityPresence(entries, mask, prefix, right[rightIndex], missing: false);
                    rightIndex++;
                }
                else
                {
                    var path = prefix + "/capabilities/" + left[leftIndex].Capability.Value;
                    if (!Masked(mask, path) && left[leftIndex].Available != right[rightIndex].Available)
                    {
                        entries.Add(new SemanticDiffEntry(path + "/available", "AvailabilityMismatch", left[leftIndex].Available ? "true" : "false", right[rightIndex].Available ? "true" : "false"));
                    }

                    leftIndex++;
                    rightIndex++;
                }
            }
        }

        private static void AddCapabilityPresence(List<SemanticDiffEntry> entries, CoverageMap? mask, string prefix, ObservedCapability capability, bool missing)
        {
            var path = prefix + "/capabilities/" + capability.Capability.Value;
            if (!Masked(mask, path))
            {
                entries.Add(new SemanticDiffEntry(path, missing ? "CapabilityMissing" : "CapabilityUnexpected", missing ? "present" : "absent", missing ? "absent" : "present"));
            }
        }

        private OutcomeReason? CompareSources(ObservationSnapshot recorded, ObservationSnapshot actual, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries)
        {
            if (profile.SourceRules.Length == 0)
            {
                return MergeWalkSources(recorded.Sources, actual.Sources, null, profile, mask, entries);
            }

            for (var index = 0; index < profile.SourceRules.Length; index++)
            {
                var rule = profile.SourceRules[index];
                var left = FindSource(recorded.Sources, rule.Source);
                var right = FindSource(actual.Sources, rule.Source);
                if (left == null && right == null)
                {
                    continue;
                }

                var incomparable = CompareSourcePair(left, right, rule, profile, mask, entries);
                if (incomparable != null)
                {
                    return incomparable;
                }
            }

            return null;
        }

        private OutcomeReason? MergeWalkSources(ImmutableArray<ObservedSource> left, ImmutableArray<ObservedSource> right, ComparedSourceRule? rule, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries)
        {
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length || rightIndex < right.Length)
            {
                var order =
                    leftIndex >= left.Length ? 1
                    : rightIndex >= right.Length ? -1
                    : string.CompareOrdinal(left[leftIndex].Key, right[rightIndex].Key);
                if (order < 0)
                {
                    if (!Masked(mask, "sources/" + left[leftIndex].Key))
                    {
                        entries.Add(new SemanticDiffEntry("sources/" + left[leftIndex].Key, "SourceMissing", "present", "absent"));
                    }

                    leftIndex++;
                }
                else if (order > 0)
                {
                    if (!Masked(mask, "sources/" + right[rightIndex].Key))
                    {
                        entries.Add(new SemanticDiffEntry("sources/" + right[rightIndex].Key, "SourceUnexpected", "absent", "present"));
                    }

                    rightIndex++;
                }
                else
                {
                    var incomparable = CompareSourcePair(left[leftIndex], right[rightIndex], rule, profile, mask, entries);
                    if (incomparable != null)
                    {
                        return incomparable;
                    }

                    leftIndex++;
                    rightIndex++;
                }
            }

            return null;
        }

        private static ObservedSource? FindSource(ImmutableArray<ObservedSource> sources, string key)
        {
            for (var index = 0; index < sources.Length; index++)
            {
                if (string.Equals(sources[index].Key, key, StringComparison.Ordinal))
                {
                    return sources[index];
                }
            }

            return null;
        }

        private OutcomeReason? CompareSourcePair(ObservedSource? recorded, ObservedSource? actual, ComparedSourceRule? rule, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries)
        {
            var incomparableOmission = (recorded == null ? null : IncomparableOmission(recorded.Omission)) ?? (actual == null ? null : IncomparableOmission(actual.Omission));
            if (incomparableOmission.HasValue)
            {
                return incomparableOmission;
            }

            var key = (recorded ?? actual)!.Key;
            var prefix = "sources/" + key;
            if (Masked(mask, prefix))
            {
                return null;
            }

            if (recorded == null || actual == null)
            {
                entries.Add(new SemanticDiffEntry(prefix, recorded == null ? "SourceUnexpected" : "SourceMissing", recorded == null ? "absent" : "present", actual == null ? "absent" : "present"));
                return null;
            }

            var recordedUnavailable = recorded.Omission.HasValue;
            var actualUnavailable = actual.Omission.HasValue;
            if (recordedUnavailable || actualUnavailable)
            {
                if (recordedUnavailable != actualUnavailable)
                {
                    entries.Add(new SemanticDiffEntry(prefix, StateMismatch, recordedUnavailable ? "unavailable" : "present", actualUnavailable ? "unavailable" : "present"));
                }

                return null;
            }

            if (!string.Equals(recorded.ContractId, actual.ContractId, StringComparison.Ordinal) || !string.Equals(recorded.ContractVersion, actual.ContractVersion, StringComparison.Ordinal))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/contract", "ContractMismatch", recorded.ContractId + "@" + recorded.ContractVersion, actual.ContractId + "@" + actual.ContractVersion));
            }

            return CompareSourceFields(recorded, actual, rule, profile, mask, entries, prefix);
        }

        private static OutcomeReason? IncomparableOmission(CoverageReason? omission)
        {
            if (!omission.HasValue || omission.Value == CoverageReason.SourceUnavailable)
            {
                return null;
            }

            return omission.Value == CoverageReason.Stale ? OutcomeReason.Stale : OutcomeReason.UnsupportedContract;
        }

        private OutcomeReason? CompareSourceFields(ObservedSource recorded, ObservedSource actual, ComparedSourceRule? rule, ReplayComparisonProfile profile, CoverageMap? mask, List<SemanticDiffEntry> entries, string prefix)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            CollectNames(recorded, names);
            CollectNames(actual, names);
            foreach (var name in names)
            {
                if (rule != null && !RuleSelects(rule.Fields, name))
                {
                    continue;
                }

                var path = prefix + "/" + name;
                if (Masked(mask, path))
                {
                    continue;
                }

                var incomparable = CompareFieldStates(path, SourceFieldState(recorded, name), SourceFieldState(actual, name), profile, entries);
                if (incomparable != null)
                {
                    return incomparable;
                }
            }

            return null;
        }

        private static void CollectNames(ObservedSource source, SortedSet<string> names)
        {
            for (var index = 0; index < source.Fields.Length; index++)
            {
                names.Add(source.Fields[index].Name);
            }

            for (var index = 0; index < source.RedactedFieldNames.Length; index++)
            {
                names.Add(source.RedactedFieldNames[index]);
            }
        }

        private static FieldState SourceFieldState(ObservedSource source, string name)
        {
            for (var index = 0; index < source.RedactedFieldNames.Length; index++)
            {
                if (string.Equals(source.RedactedFieldNames[index], name, StringComparison.Ordinal))
                {
                    return FieldState.Redacted();
                }
            }

            for (var index = 0; index < source.Fields.Length; index++)
            {
                if (string.Equals(source.Fields[index].Name, name, StringComparison.Ordinal))
                {
                    return FieldState.Value(source.Fields[index].Value);
                }
            }

            return FieldState.Absent();
        }

        private readonly struct FieldState
        {
            private enum StateKind
            {
                Value,
                Null,
                Absent,
                Redacted,
            }

            private readonly StateKind _kind;
            private readonly FieldValue _value;

            private FieldState(StateKind kind, FieldValue value)
            {
                _kind = kind;
                _value = value;
            }

            internal static FieldState Value(FieldValue value) => value.Kind == FieldValueKind.Null ? new FieldState(StateKind.Null, default) : new FieldState(StateKind.Value, value);

            internal static FieldState Absent() => new FieldState(StateKind.Absent, default);

            internal static FieldState Redacted() => new FieldState(StateKind.Redacted, default);

            internal bool IsValue => _kind == StateKind.Value;

            internal FieldValue ValueOf => _value;

            internal bool SameStateAs(FieldState other) => _kind == other._kind;

            internal string Render() =>
                _kind switch
                {
                    StateKind.Value => "value:" + _value,
                    StateKind.Null => "null",
                    StateKind.Absent => "absent",
                    _ => "redacted",
                };
        }

        private OutcomeReason? CompareFieldStates(string path, FieldState recorded, FieldState actual, ReplayComparisonProfile profile, List<SemanticDiffEntry> entries)
        {
            if (!recorded.SameStateAs(actual))
            {
                entries.Add(new SemanticDiffEntry(path, StateMismatch, recorded.Render(), actual.Render()));
                return null;
            }

            if (!recorded.IsValue)
            {
                return null;
            }

            var recordedValue = recorded.ValueOf;
            var actualValue = actual.ValueOf;
            var rule = FindNormalization(profile, path);
            if (rule != null)
            {
                if (!_normalizers.TryGetValue(rule.NormalizerCode, out var normalizer))
                {
                    return new OutcomeReason("UnknownNormalizer");
                }

                recordedValue = normalizer.Normalize(recordedValue);
                actualValue = normalizer.Normalize(actualValue);
            }

            if (!recordedValue.Equals(actualValue))
            {
                entries.Add(new SemanticDiffEntry(path, ValueMismatch, "value:" + recordedValue, "value:" + actualValue));
            }

            return null;
        }

        private static NormalizationRule? FindNormalization(ReplayComparisonProfile profile, string path)
        {
            for (var index = 0; index < profile.NormalizationRules.Length; index++)
            {
                if (string.Equals(profile.NormalizationRules[index].FieldPath, path, StringComparison.Ordinal))
                {
                    return profile.NormalizationRules[index];
                }
            }

            return null;
        }

        private sealed class IdentityNormalizer : IValueNormalizer
        {
            internal static IdentityNormalizer Instance { get; } = new IdentityNormalizer();

            public string Code => NormalizationRule.Identity;

            public FieldValue Normalize(FieldValue value) => value;
        }
    }
}
