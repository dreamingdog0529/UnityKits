using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Comparison
{
    public sealed class SemanticComparator
    {
        private const string StateMismatch = "StateMismatch";
        private const string ValueMismatch = "ValueMismatch";

        private readonly ComparisonVocabulary _vocabulary;

        public SemanticComparator(ComparisonVocabulary vocabulary)
        {
            this._vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        }

        public ComparisonResult CompareState(ObservationMaterialization recorded, ObservationMaterialization actual, ReplayComparisonProfile profile)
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
                return ComparisonResult.Incomparable(new IncomparableReason("UnsupportedNodeMatching"));
            }

            if (profile.ItemKeyRules.Count > 0 || profile.CollectionRules.Count > 0)
            {
                return ComparisonResult.Incomparable(new IncomparableReason("UnsupportedProfileRule"));
            }

            for (var index = 0; index < profile.NodeRules.Count; index++)
            {
                if (AnyMultiSegment(profile.NodeRules[index].Fields))
                {
                    return ComparisonResult.Incomparable(new IncomparableReason("UnsupportedProfileRule"));
                }
            }

            for (var index = 0; index < profile.SourceRules.Count; index++)
            {
                if (AnyMultiSegment(profile.SourceRules[index].Fields))
                {
                    return ComparisonResult.Incomparable(new IncomparableReason("UnsupportedProfileRule"));
                }
            }

            for (var index = 0; index < profile.ExtensionPolicies.Count; index++)
            {
                if (profile.ExtensionPolicies[index].Mandatory)
                {
                    return ComparisonResult.Incomparable(IncomparableReason.UnknownMandatoryExtension);
                }
            }

            if (!BasisMatchesProfile(recorded.Basis, profile) || !BasisMatchesProfile(actual.Basis, profile) || !recorded.Basis.Domain.Equals(actual.Basis.Domain))
            {
                return ComparisonResult.Incomparable(new IncomparableReason("ViewMismatch"));
            }

            CompletenessMap? mask = null;
            if (!recorded.Completeness.IsComplete || !actual.Completeness.IsComplete)
            {
                if (profile.RequireCompleteForScope)
                {
                    return ComparisonResult.Incomparable(IncomparableReason.Incompleteness);
                }

                if (!recorded.Completeness.Equals(actual.Completeness))
                {
                    return ComparisonResult.Incomparable(IncomparableReason.Incompleteness);
                }

                mask = recorded.Completeness;
            }

            var entries = new List<SemanticDiffEntry>();
            var incomparable = CompareNodes(recorded, actual, profile, mask, entries) ?? CompareSources(recorded, actual, profile, mask, entries);
            if (incomparable.HasValue)
            {
                return ComparisonResult.Incomparable(incomparable.Value);
            }

            return entries.Count == 0 ? ComparisonResult.Equal : ComparisonResult.Diverged(new SemanticDiff(ValueArray<SemanticDiffEntry>.From(entries)));
        }

        private static bool BasisMatchesProfile(ObservationBasis basis, ReplayComparisonProfile profile) => basis.View.Equals(profile.RecordView) && string.Equals(basis.Scope, profile.Scope, StringComparison.Ordinal);

        private static bool AnyMultiSegment(ValueArray<string> fields)
        {
            for (var index = 0; index < fields.Count; index++)
            {
                if (fields[index].Contains('/'))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Masked(CompletenessMap? mask, string path) => mask != null && mask.TryGetReason(new FieldPath(path), out _);

        private IncomparableReason? CompareNodes(ObservationMaterialization recorded, ObservationMaterialization actual, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries)
        {
            var left = recorded.Nodes;
            var right = actual.Nodes;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Count || rightIndex < right.Count)
            {
                var order =
                    leftIndex >= left.Count ? 1
                    : rightIndex >= right.Count ? -1
                    : string.CompareOrdinal(left[leftIndex].Key.Value, right[rightIndex].Key.Value);
                if (order < 0)
                {
                    if (!Masked(mask, "nodes/" + left[leftIndex].Key.Value))
                    {
                        entries.Add(new SemanticDiffEntry("nodes/" + left[leftIndex].Key.Value, "NodeMissing", "present", "absent"));
                    }

                    leftIndex++;
                }
                else if (order > 0)
                {
                    if (!Masked(mask, "nodes/" + right[rightIndex].Key.Value))
                    {
                        entries.Add(new SemanticDiffEntry("nodes/" + right[rightIndex].Key.Value, "NodeUnexpected", "absent", "present"));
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

        private IncomparableReason? CompareNode(MaterializedNode recorded, MaterializedNode actual, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries)
        {
            var prefix = "nodes/" + recorded.Key.Value;
            if (Masked(mask, prefix))
            {
                return null;
            }

            if (!recorded.Role.Equals(actual.Role))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/role", ValueMismatch, recorded.Role.Value, actual.Role.Value));
            }

            if (!Nullable.Equals(recorded.Parent, actual.Parent))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/parent", ValueMismatch, recorded.Parent?.Value ?? "none", actual.Parent?.Value ?? "none"));
            }

            if (recorded.VisibleChildCount != actual.VisibleChildCount)
            {
                entries.Add(new SemanticDiffEntry(prefix + "/children", "CountMismatch", recorded.VisibleChildCount.ToString(System.Globalization.CultureInfo.InvariantCulture), actual.VisibleChildCount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
            for (var index = 0; index < profile.NodeRules.Count; index++)
            {
                if (string.Equals(profile.NodeRules[index].RoleCode, roleCode, StringComparison.Ordinal))
                {
                    return profile.NodeRules[index];
                }
            }

            return null;
        }

        private IncomparableReason? CompareAttributes(MaterializedNode recorded, MaterializedNode actual, ComparedNodeRule? rule, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries, string prefix)
        {
            var left = recorded.Attributes;
            var right = actual.Attributes;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Count || rightIndex < right.Count)
            {
                var order =
                    leftIndex >= left.Count ? 1
                    : rightIndex >= right.Count ? -1
                    : string.CompareOrdinal(left[leftIndex].Name, right[rightIndex].Name);
                MaterializedAttribute? leftAttribute = null;
                MaterializedAttribute? rightAttribute = null;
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

        private static bool RuleSelects(ValueArray<string> fields, string name)
        {
            for (var index = 0; index < fields.Count; index++)
            {
                if (string.Equals(fields[index], name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void CompareCapabilities(MaterializedNode recorded, MaterializedNode actual, CompletenessMap? mask, List<SemanticDiffEntry> entries, string prefix)
        {
            var left = recorded.Capabilities;
            var right = actual.Capabilities;
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Count || rightIndex < right.Count)
            {
                if (leftIndex >= left.Count)
                {
                    AddCapabilityPresence(entries, mask, prefix, right[rightIndex], missing: false);
                    rightIndex++;
                    continue;
                }

                if (rightIndex >= right.Count)
                {
                    AddCapabilityPresence(entries, mask, prefix, left[leftIndex], missing: true);
                    leftIndex++;
                    continue;
                }

                var idsEqual = string.Equals(left[leftIndex].Contract.Id.Value, right[rightIndex].Contract.Id.Value, StringComparison.Ordinal);
                if (!idsEqual)
                {
                    if (MaterializedCapability.CompareCanonical(left[leftIndex], right[rightIndex]) < 0)
                    {
                        AddCapabilityPresence(entries, mask, prefix, left[leftIndex], missing: true);
                        leftIndex++;
                    }
                    else
                    {
                        AddCapabilityPresence(entries, mask, prefix, right[rightIndex], missing: false);
                        rightIndex++;
                    }

                    continue;
                }

                {
                    var id = left[leftIndex].Contract.Id.Value;
                    var leftEnd = RunEnd(left, leftIndex);
                    var rightEnd = RunEnd(right, rightIndex);
                    var path = prefix + "/capabilities/" + id;
                    if (Masked(mask, path))
                    {
                        leftIndex = leftEnd;
                        rightIndex = rightEnd;
                        continue;
                    }

                    if (leftEnd - leftIndex == 1 && rightEnd - rightIndex == 1)
                    {
                        if (!left[leftIndex].Contract.Version.Equals(right[rightIndex].Contract.Version))
                        {
                            entries.Add(new SemanticDiffEntry(path + "/version", "VersionMismatch", left[leftIndex].Contract.Version.ToString(), right[rightIndex].Contract.Version.ToString()));
                        }

                        if (left[leftIndex].Available != right[rightIndex].Available)
                        {
                            entries.Add(new SemanticDiffEntry(path + "/available", "AvailabilityMismatch", left[leftIndex].Available ? "true" : "false", right[rightIndex].Available ? "true" : "false"));
                        }
                    }
                    else
                    {
                        CompareCapabilityRuns(left, leftIndex, leftEnd, right, rightIndex, rightEnd, entries, path);
                    }

                    leftIndex = leftEnd;
                    rightIndex = rightEnd;
                }
            }
        }

        private static void AddCapabilityPresence(List<SemanticDiffEntry> entries, CompletenessMap? mask, string prefix, MaterializedCapability capability, bool missing)
        {
            var path = prefix + "/capabilities/" + capability.Contract.Id.Value;
            if (!Masked(mask, path))
            {
                entries.Add(new SemanticDiffEntry(path, missing ? "CapabilityMissing" : "CapabilityUnexpected", missing ? "present" : "absent", missing ? "absent" : "present"));
            }
        }

        private static int RunEnd(ValueArray<MaterializedCapability> capabilities, int start)
        {
            var end = start + 1;
            while (end < capabilities.Count && string.Equals(capabilities[end].Contract.Id.Value, capabilities[start].Contract.Id.Value, StringComparison.Ordinal))
            {
                end++;
            }

            return end;
        }

        private static void CompareCapabilityRuns(ValueArray<MaterializedCapability> left, int leftIndex, int leftEnd, ValueArray<MaterializedCapability> right, int rightIndex, int rightEnd, List<SemanticDiffEntry> entries, string path)
        {
            while (leftIndex < leftEnd || rightIndex < rightEnd)
            {
                var order =
                    leftIndex >= leftEnd ? 1
                    : rightIndex >= rightEnd ? -1
                    : MaterializedCapability.CompareCanonical(left[leftIndex], right[rightIndex]);
                if (order < 0)
                {
                    entries.Add(new SemanticDiffEntry(path + "/version", "CapabilityMissing", left[leftIndex].Contract.Version.ToString(), "absent"));
                    leftIndex++;
                }
                else if (order > 0)
                {
                    entries.Add(new SemanticDiffEntry(path + "/version", "CapabilityUnexpected", "absent", right[rightIndex].Contract.Version.ToString()));
                    rightIndex++;
                }
                else
                {
                    if (left[leftIndex].Available != right[rightIndex].Available)
                    {
                        entries.Add(new SemanticDiffEntry(path + "/available", "AvailabilityMismatch", left[leftIndex].Available ? "true" : "false", right[rightIndex].Available ? "true" : "false"));
                    }

                    leftIndex++;
                    rightIndex++;
                }
            }
        }

        private IncomparableReason? CompareSources(ObservationMaterialization recorded, ObservationMaterialization actual, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries)
        {
            if (profile.SourceRules.Count == 0)
            {
                return MergeWalkSources(recorded.Sources, actual.Sources, null, profile, mask, entries);
            }

            for (var index = 0; index < profile.SourceRules.Count; index++)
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

        private IncomparableReason? MergeWalkSources(ValueArray<MaterializedSource> left, ValueArray<MaterializedSource> right, ComparedSourceRule? rule, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries)
        {
            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Count || rightIndex < right.Count)
            {
                var order =
                    leftIndex >= left.Count ? 1
                    : rightIndex >= right.Count ? -1
                    : string.CompareOrdinal(left[leftIndex].Key.Value, right[rightIndex].Key.Value);
                if (order < 0)
                {
                    if (!Masked(mask, "sources/" + left[leftIndex].Key.Value))
                    {
                        entries.Add(new SemanticDiffEntry("sources/" + left[leftIndex].Key.Value, "SourceMissing", "present", "absent"));
                    }

                    leftIndex++;
                }
                else if (order > 0)
                {
                    if (!Masked(mask, "sources/" + right[rightIndex].Key.Value))
                    {
                        entries.Add(new SemanticDiffEntry("sources/" + right[rightIndex].Key.Value, "SourceUnexpected", "absent", "present"));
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

        private static MaterializedSource? FindSource(ValueArray<MaterializedSource> sources, StateSourceKey key)
        {
            for (var index = 0; index < sources.Count; index++)
            {
                if (sources[index].Key.Equals(key))
                {
                    return sources[index];
                }
            }

            return null;
        }

        private IncomparableReason? CompareSourcePair(MaterializedSource? recorded, MaterializedSource? actual, ComparedSourceRule? rule, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries)
        {
            var incomparableOmission = (recorded == null ? null : IncomparableOmission(recorded.Omission)) ?? (actual == null ? null : IncomparableOmission(actual.Omission));
            if (incomparableOmission.HasValue)
            {
                return incomparableOmission;
            }

            var key = (recorded ?? actual)!.Key.Value;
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

            if (!recorded.Contract.Equals(actual.Contract))
            {
                entries.Add(new SemanticDiffEntry(prefix + "/contract", "ContractMismatch", RenderContract(recorded.Contract), RenderContract(actual.Contract)));
            }

            return CompareSourceFields(recorded, actual, rule, profile, mask, entries, prefix);
        }

        private static IncomparableReason? IncomparableOmission(CompletenessReason? omission)
        {
            if (!omission.HasValue || omission.Value == CompletenessReason.SourceUnavailable)
            {
                return null;
            }

            return IncomparableReason.FromUnevaluable(omission.Value == CompletenessReason.Stale ? UnevaluableReason.Stale : UnevaluableReason.UnsupportedContract);
        }

        private static string RenderContract(StateSourceContractRef contract) => contract.Id.Value + "@" + contract.Version;

        private IncomparableReason? CompareSourceFields(MaterializedSource recorded, MaterializedSource actual, ComparedSourceRule? rule, ReplayComparisonProfile profile, CompletenessMap? mask, List<SemanticDiffEntry> entries, string prefix)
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

        private static void CollectNames(MaterializedSource source, SortedSet<string> names)
        {
            for (var index = 0; index < source.Fields.Count; index++)
            {
                names.Add(source.Fields[index].Name);
            }

            for (var index = 0; index < source.RedactedFieldNames.Count; index++)
            {
                names.Add(source.RedactedFieldNames[index]);
            }
        }

        private static FieldState SourceFieldState(MaterializedSource source, string name)
        {
            for (var index = 0; index < source.RedactedFieldNames.Count; index++)
            {
                if (string.Equals(source.RedactedFieldNames[index], name, StringComparison.Ordinal))
                {
                    return FieldState.Redacted();
                }
            }

            for (var index = 0; index < source.Fields.Count; index++)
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
                this._kind = kind;
                this._value = value;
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

        private IncomparableReason? CompareFieldStates(string path, FieldState recorded, FieldState actual, ReplayComparisonProfile profile, List<SemanticDiffEntry> entries)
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
                if (!_vocabulary.TryGetNormalizer(rule.NormalizerCode, out var normalizer))
                {
                    return new IncomparableReason("UnknownNormalizer");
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
            for (var index = 0; index < profile.NormalizationRules.Count; index++)
            {
                if (string.Equals(profile.NormalizationRules[index].FieldPath, path, StringComparison.Ordinal))
                {
                    return profile.NormalizationRules[index];
                }
            }

            return null;
        }
    }
}
