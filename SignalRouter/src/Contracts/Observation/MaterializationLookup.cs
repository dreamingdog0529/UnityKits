using System;

namespace SignalRouter.Contracts
{
    public sealed class MaterializationLookup : IObservationLookup
    {
        private readonly ObservationMaterialization _materialization;

        public MaterializationLookup(ObservationMaterialization materialization)
        {
            this._materialization = materialization
                ?? throw new ArgumentNullException(nameof(materialization));
        }

        public ObservationBasis Basis => _materialization.Basis;

        public FieldLookup Lookup(FieldPath path)
        {
            // Span でパースしたパスの形です。検索のときに分割も割り当てもしません。
            var remaining = path.Value.AsSpan();
            var first = NextSegment(ref remaining);
            if (first.SequenceEqual("nodes".AsSpan()))
            {
                var key = NextSegment(ref remaining);
                var kind = NextSegment(ref remaining);
                var name = NextSegment(ref remaining);
                if (
                    remaining.Length == 0
                    && !name.IsEmpty
                    && kind.SequenceEqual("attributes".AsSpan())
                )
                {
                    if (!TryFindNode(key, out var node))
                    {
                        // 登録されていないノードも、隠されたノードも、スコープ外のノードも、同じように
                        // 答えます。切り捨てられた領域は、その理由を答えます。
                        return IncompleteOr(path, FieldLookup.OutOfScope);
                    }

                    // インデックスで回します。ValueArray の foreach は列挙子をボックス化するからです (B1)。
                    var attributes = node.Attributes;
                    for (var i = 0; i < attributes.Count; i++)
                    {
                        var attribute = attributes[i];
                        if (attribute.Name.AsSpan().SequenceEqual(name))
                        {
                            return attribute.Redacted
                                ? FieldLookup.Redacted
                                : FieldLookup.Present(attribute.Value);
                        }
                    }

                    return IncompleteOr(path, FieldLookup.Absent);
                }

                return FieldLookup.OutOfScope;
            }

            if (first.SequenceEqual("sources".AsSpan()))
            {
                var sourceKey = NextSegment(ref remaining);
                var fieldName = NextSegment(ref remaining);
                if (remaining.Length == 0 && !fieldName.IsEmpty)
                {
                    return LookupSource(path, sourceKey, fieldName);
                }
            }

            return FieldLookup.OutOfScope;
        }

        public CollectionCountLookup CountCollection(FieldPath path)
        {
            var remaining = path.Value.AsSpan();
            var first = NextSegment(ref remaining);
            if (first.SequenceEqual("nodes".AsSpan()))
            {
                var key = NextSegment(ref remaining);
                var kind = NextSegment(ref remaining);
                if (remaining.Length == 0 && kind.SequenceEqual("children".AsSpan()))
                {
                    if (!TryFindNode(key, out var node))
                    {
                        return _materialization.Completeness.TryGetReason(path, out var reason)
                            ? CollectionCountLookup.Incomplete(reason)
                            : CollectionCountLookup.OutOfScope;
                    }

                    return CollectionCountLookup.Present(node.VisibleChildCount);
                }
            }

            return CollectionCountLookup.OutOfScope;
        }

        private static ReadOnlySpan<char> NextSegment(ref ReadOnlySpan<char> remaining)
        {
            var separator = remaining.IndexOf('/');
            if (separator < 0)
            {
                var last = remaining;
                remaining = default;
                return last;
            }

            var segment = remaining.Slice(0, separator);
            remaining = remaining.Slice(separator + 1);
            return segment;
        }

        private FieldLookup LookupSource(
            FieldPath path,
            ReadOnlySpan<char> sourceKey,
            ReadOnlySpan<char> fieldName
        )
        {
            if (!TryFindSource(sourceKey, out var source))
            {
                // 隠されたソースと登録されていないソースは、同じように答えます。
                return IncompleteOr(path, FieldLookup.OutOfScope);
            }

            if (source.Omission.HasValue)
            {
                return FieldLookup.Incomplete(source.Omission.Value);
            }

            // インデックスで回します。ValueArray の foreach は列挙子をボックス化するからです (B1)。
            var redactedNames = source.RedactedFieldNames;
            for (var i = 0; i < redactedNames.Count; i++)
            {
                if (redactedNames[i].AsSpan().SequenceEqual(fieldName))
                {
                    return FieldLookup.Redacted;
                }
            }

            var fields = source.Fields;
            for (var i = 0; i < fields.Count; i++)
            {
                if (fields[i].Name.AsSpan().SequenceEqual(fieldName))
                {
                    return FieldLookup.Present(fields[i].Value);
                }
            }

            return IncompleteOr(path, FieldLookup.Absent);
        }

        private FieldLookup IncompleteOr(FieldPath path, FieldLookup fallback)
        {
            return _materialization.Completeness.TryGetReason(path, out var reason)
                ? FieldLookup.Incomplete(reason)
                : fallback;
        }

        private bool TryFindNode(ReadOnlySpan<char> key, out MaterializedNode node)
        {
            // ノードは構築のときに序数順に並んでいます (ObservationMaterialization の不変条件です)。
            // なので走査ではなく二分探索をします。Span の CompareTo と Ordinal の組み合わせは、
            // CompareOrdinal と同じ順序です。
            var nodes = _materialization.Nodes;
            var low = 0;
            var high = nodes.Count - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var comparison = nodes[middle]
                    .Key.Value.AsSpan()
                    .CompareTo(key, StringComparison.Ordinal);
                if (comparison == 0)
                {
                    node = nodes[middle];
                    return true;
                }

                if (comparison < 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            node = null!;
            return false;
        }

        private bool TryFindSource(ReadOnlySpan<char> key, out MaterializedSource source)
        {
            // ソースも、構築のときの同じ序数順の並びを共有します。
            var sources = _materialization.Sources;
            var low = 0;
            var high = sources.Count - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var comparison = sources[middle]
                    .Key.Value.AsSpan()
                    .CompareTo(key, StringComparison.Ordinal);
                if (comparison == 0)
                {
                    source = sources[middle];
                    return true;
                }

                if (comparison < 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            source = null!;
            return false;
        }
    }
}
