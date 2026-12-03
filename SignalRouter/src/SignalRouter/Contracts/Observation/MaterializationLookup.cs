using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class MaterializationLookup : IObservationLookup
    {
        private readonly ObservationMaterialization _materialization;

        public MaterializationLookup(ObservationMaterialization materialization)
        {
            this._materialization = materialization ?? throw new ArgumentNullException(nameof(materialization));
        }

        public ObservationBasis Basis => _materialization.Basis;

        public FieldLookup Lookup(FieldPath path)
        {
            // 検索のときに分割も割り当てもしないよう、Spanでパースしたパスの形で持つ
            var remaining = path.Value.AsSpan();
            var first = NextSegment(ref remaining);
            if (first.SequenceEqual("nodes".AsSpan()))
            {
                var key = NextSegment(ref remaining);
                var kind = NextSegment(ref remaining);
                var name = NextSegment(ref remaining);
                if (remaining.Length == 0 && !name.IsEmpty && kind.SequenceEqual("attributes".AsSpan()))
                {
                    if (!TryFindNode(key, out var node))
                    {
                        return IncompleteOr(path, FieldLookup.OutOfScope);
                    }

                    // インデックスで回す。ImmutableArrayのforeachは列挙子をボックス化するため
                    var attributes = node.Attributes;
                    for (var i = 0; i < attributes.Length; i++)
                    {
                        var attribute = attributes[i];
                        if (attribute.Name.AsSpan().SequenceEqual(name))
                        {
                            return attribute.Redacted ? FieldLookup.Redacted : FieldLookup.Present(attribute.Value);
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
                        return _materialization.Coverage.TryGetReason(path, out var reason) ? CollectionCountLookup.Incomplete(reason) : CollectionCountLookup.OutOfScope;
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

        private FieldLookup LookupSource(FieldPath path, ReadOnlySpan<char> sourceKey, ReadOnlySpan<char> fieldName)
        {
            if (!TryFindSource(sourceKey, out var source))
            {
                return IncompleteOr(path, FieldLookup.OutOfScope);
            }

            if (source.Omission.HasValue)
            {
                return FieldLookup.Incomplete(source.Omission.Value);
            }

            // インデックスで回す。ImmutableArrayのforeachは列挙子をボックス化するため
            var redactedNames = source.RedactedFieldNames;
            for (var i = 0; i < redactedNames.Length; i++)
            {
                if (redactedNames[i].AsSpan().SequenceEqual(fieldName))
                {
                    return FieldLookup.Redacted;
                }
            }

            var fields = source.Fields;
            for (var i = 0; i < fields.Length; i++)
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
            return _materialization.Coverage.TryGetReason(path, out var reason) ? FieldLookup.Incomplete(reason) : fallback;
        }

        private bool TryFindNode(ReadOnlySpan<char> key, out MaterializedNode node)
        {
            // 走査ではなく二分探索にする。ノードは構築時に序数順に並んでいるため
            var nodes = _materialization.Nodes;
            var low = 0;
            var high = nodes.Length - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var comparison = nodes[middle].Key.Value.AsSpan().CompareTo(key, StringComparison.Ordinal);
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
            var sources = _materialization.Sources;
            var low = 0;
            var high = sources.Length - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var comparison = sources[middle].Key.Value.AsSpan().CompareTo(key, StringComparison.Ordinal);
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
