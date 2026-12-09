using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug.Signals
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum SignalStateDiffKind
    {
        MissingNode = 0,
        ExtraNode = 1,
        NodeKindMismatch = 2,
        NodeEnabledMismatch = 3,
        NodeValueMismatch = 4,
        MissingSection = 5,
        ExtraSection = 6,
        SectionDataMismatch = 7,
    }

    public sealed class SignalStateDiff
    {
        public SignalStateDiff(SignalStateDiffKind kind, string targetId, string message)
        {
            Kind = kind;
            TargetId = targetId;
            Message = message;
        }

        public SignalStateDiffKind Kind { get; }

        public string TargetId { get; }

        public string Message { get; }
    }

    public sealed class SignalStateComparisonResult
    {
        public SignalStateComparisonResult(IReadOnlyList<SignalStateDiff> diffs)
        {
            Diffs = diffs ?? throw new ArgumentNullException(nameof(diffs));
        }

        public IReadOnlyList<SignalStateDiff> Diffs { get; }

        public bool IsMatch => Diffs.Count == 0;
    }

    public static class SignalStateComparer
    {
        public static SignalStateComparisonResult Compare(SignalStateSnapshot expected, SignalStateSnapshot actual)
        {
            if (expected is null)
            {
                throw new ArgumentNullException(nameof(expected));
            }

            if (actual is null)
            {
                throw new ArgumentNullException(nameof(actual));
            }

            var diffs = new List<SignalStateDiff>();
            CompareNodes(expected, actual, diffs);
            CompareSections(expected, actual, diffs);
            return new SignalStateComparisonResult(diffs.AsReadOnly());
        }

        private static void CompareNodes(
            SignalStateSnapshot expected,
            SignalStateSnapshot actual,
            List<SignalStateDiff> diffs
        )
        {
            for (var i = 0; i < expected.Nodes.Count; i++)
            {
                var exp = expected.Nodes[i];
                if (!actual.TryGetNode(exp.Id, out var act))
                {
                    diffs.Add(
                        new SignalStateDiff(SignalStateDiffKind.MissingNode, exp.Id, $"Node '{exp.Id}' missing.")
                    );
                    continue;
                }

                if (exp.Kind != act.Kind)
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.NodeKindMismatch,
                            exp.Id,
                            $"Node '{exp.Id}' kind expected {exp.Kind}, got {act.Kind}."
                        )
                    );
                }

                if (exp.IsEnabled != act.IsEnabled)
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.NodeEnabledMismatch,
                            exp.Id,
                            $"Node '{exp.Id}' enabled expected {exp.IsEnabled}, got {act.IsEnabled}."
                        )
                    );
                }

                if (!exp.Value.Equals(act.Value))
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.NodeValueMismatch,
                            exp.Id,
                            $"Node '{exp.Id}' value expected '{exp.Value}', got '{act.Value}'."
                        )
                    );
                }
            }

            for (var i = 0; i < actual.Nodes.Count; i++)
            {
                var act = actual.Nodes[i];
                if (!expected.TryGetNode(act.Id, out _))
                {
                    diffs.Add(
                        new SignalStateDiff(SignalStateDiffKind.ExtraNode, act.Id, $"Unexpected node '{act.Id}'.")
                    );
                }
            }
        }

        private static void CompareSections(
            SignalStateSnapshot expected,
            SignalStateSnapshot actual,
            List<SignalStateDiff> diffs
        )
        {
            for (var i = 0; i < expected.Sections.Count; i++)
            {
                var exp = expected.Sections[i];
                if (!actual.TryGetSection(exp.Name, out var act))
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.MissingSection,
                            exp.Name,
                            $"Section '{exp.Name}' missing."
                        )
                    );
                    continue;
                }

                if (!string.Equals(exp.Error, act.Error, StringComparison.Ordinal) || !JsonEquals(exp.Data, act.Data))
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.SectionDataMismatch,
                            exp.Name,
                            $"Section '{exp.Name}' content mismatch."
                        )
                    );
                }
            }

            for (var i = 0; i < actual.Sections.Count; i++)
            {
                var act = actual.Sections[i];
                if (!expected.TryGetSection(act.Name, out _))
                {
                    diffs.Add(
                        new SignalStateDiff(
                            SignalStateDiffKind.ExtraSection,
                            act.Name,
                            $"Unexpected section '{act.Name}'."
                        )
                    );
                }
            }
        }

        private static bool JsonEquals(JsonElement? a, JsonElement? b)
        {
            if (a is null && b is null)
            {
                return true;
            }

            if (a is null || b is null)
            {
                return false;
            }

            return JsonElementEquals(a.Value, b.Value);
        }

        private static bool JsonElementEquals(JsonElement left, JsonElement right)
        {
            if (left.ValueKind != right.ValueKind)
            {
                return false;
            }

            switch (left.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    return true;
                case JsonValueKind.Number:
                    return left.GetDouble().Equals(right.GetDouble());
                case JsonValueKind.String:
                    return string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal);
                case JsonValueKind.Array:
                    if (left.GetArrayLength() != right.GetArrayLength())
                    {
                        return false;
                    }

                    var leftEnum = left.EnumerateArray();
                    var rightEnum = right.EnumerateArray();
                    while (leftEnum.MoveNext() && rightEnum.MoveNext())
                    {
                        if (!JsonElementEquals(leftEnum.Current, rightEnum.Current))
                        {
                            return false;
                        }
                    }

                    return true;
                case JsonValueKind.Object:
                    var leftCount = 0;
                    foreach (var prop in left.EnumerateObject())
                    {
                        leftCount++;
                        if (
                            !right.TryGetProperty(prop.Name, out var rightProp)
                            || !JsonElementEquals(prop.Value, rightProp)
                        )
                        {
                            return false;
                        }
                    }

                    var rightCount = 0;
                    foreach (var _ in right.EnumerateObject())
                    {
                        rightCount++;
                    }

                    return leftCount == rightCount;
                default:
                    return false;
            }
        }
    }
}
