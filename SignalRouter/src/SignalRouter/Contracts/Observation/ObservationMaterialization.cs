using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class MaterializedAttribute : IEquatable<MaterializedAttribute>
    {
        public MaterializedAttribute(string name, FieldValue value, bool redacted)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (redacted && !value.IsDefault)
            {
                throw new ArgumentException("A redacted attribute never carries a value.", nameof(value));
            }

            if (!redacted && value.IsDefault)
            {
                throw new ArgumentException("A non-redacted attribute requires a value (use FieldValue.Null for explicit null).", nameof(value));
            }

            Value = value;
            Redacted = redacted;
        }

        public string Name { get; }

        public FieldValue Value { get; }

        public bool Redacted { get; }

        public bool Equals(MaterializedAttribute? other) => other != null && string.Equals(Name, other.Name, StringComparison.Ordinal) && Value.Equals(other.Value) && Redacted == other.Redacted;

        public override bool Equals(object? obj) => Equals(obj as MaterializedAttribute);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Name), Value.GetHashCode());
            return ContractGrammar.CombineHashes(hash, Redacted ? 1 : 0);
        }
    }

    public sealed class MaterializedCapability : IEquatable<MaterializedCapability>
    {
        public static int CompareCanonical(MaterializedCapability left, MaterializedCapability right)
        {
            if (left == null)
            {
                throw new ArgumentNullException(nameof(left));
            }

            if (right == null)
            {
                throw new ArgumentNullException(nameof(right));
            }

            Span<char> leftTail = stackalloc char[24];
            Span<char> rightTail = stackalloc char[24];
            var leftLength = FormatVersionTail(left.Capability.Version, leftTail);
            var rightLength = FormatVersionTail(right.Capability.Version, rightTail);
            return CompareConcat(left.Capability.Id.Value.AsSpan(), leftTail.Slice(0, leftLength), right.Capability.Id.Value.AsSpan(), rightTail.Slice(0, rightLength));
        }

        private static int FormatVersionTail(ContractVersion version, Span<char> destination)
        {
            destination[0] = '@';
            var offset = 1;
            version.Major.TryFormat(destination.Slice(offset), out var written, provider: System.Globalization.CultureInfo.InvariantCulture);
            offset += written;
            destination[offset++] = '.';
            version.Minor.TryFormat(destination.Slice(offset), out written, provider: System.Globalization.CultureInfo.InvariantCulture);
            return offset + written;
        }

        private static int CompareConcat(ReadOnlySpan<char> leftHead, ReadOnlySpan<char> leftTail, ReadOnlySpan<char> rightHead, ReadOnlySpan<char> rightTail)
        {
            var leftLength = leftHead.Length + leftTail.Length;
            var rightLength = rightHead.Length + rightTail.Length;
            var shared = Math.Min(leftLength, rightLength);
            for (var i = 0; i < shared; i++)
            {
                var leftChar = i < leftHead.Length ? leftHead[i] : leftTail[i - leftHead.Length];
                var rightChar = i < rightHead.Length ? rightHead[i] : rightTail[i - rightHead.Length];
                if (leftChar != rightChar)
                {
                    return leftChar - rightChar;
                }
            }

            return leftLength - rightLength;
        }

        public MaterializedCapability(CapabilityRef capability, bool available)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("A materialized capability requires a non-default capability.", nameof(capability));
            }

            Capability = capability;
            Available = available;
        }

        public CapabilityRef Capability { get; }

        public bool Available { get; }

        public bool Equals(MaterializedCapability? other) => other != null && Capability.Equals(other.Capability) && Available == other.Available;

        public override bool Equals(object? obj) => Equals(obj as MaterializedCapability);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Capability.GetHashCode(), Available ? 1 : 0);
    }

    public sealed class MaterializedNode : IEquatable<MaterializedNode>
    {
        public MaterializedNode(AuthorKey key, NodeRole role, AuthorKey? parent, ImmutableArray<MaterializedAttribute> attributes, ImmutableArray<MaterializedCapability> capabilities, int visibleChildCount)
        {
            if (key.IsDefault)
            {
                throw new ArgumentException("A materialized node requires a key.", nameof(key));
            }

            if (role.IsDefault)
            {
                throw new ArgumentException("A materialized node requires a role.", nameof(role));
            }

            if (parent.HasValue && parent.Value.IsDefault)
            {
                throw new ArgumentException("A present parent must be non-default.", nameof(parent));
            }

            if (visibleChildCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(visibleChildCount));
            }

            Key = key;
            Role = role;
            Parent = parent;
            Attributes = SortUnique(attributes, _attributeOrder, nameof(attributes));
            Capabilities = SortUnique(capabilities, _capabilityOrder, nameof(capabilities));
            VisibleChildCount = visibleChildCount;
        }

        public AuthorKey Key { get; }

        public NodeRole Role { get; }

        public AuthorKey? Parent { get; }

        public ImmutableArray<MaterializedAttribute> Attributes { get; }

        public ImmutableArray<MaterializedCapability> Capabilities { get; }

        public int VisibleChildCount { get; }

        public bool Equals(MaterializedNode? other) => other != null && Key.Equals(other.Key) && Role.Equals(other.Role) && Nullable.Equals(Parent, other.Parent) && ContractGrammar.SequenceEquals(Attributes, other.Attributes) && ContractGrammar.SequenceEquals(Capabilities, other.Capabilities) && VisibleChildCount == other.VisibleChildCount;

        public override bool Equals(object? obj) => Equals(obj as MaterializedNode);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Key.GetHashCode(), Role.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Parent?.GetHashCode() ?? 0);
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Attributes));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Capabilities));
            return ContractGrammar.CombineHashes(hash, VisibleChildCount);
        }

        internal static string CapabilityOrderKey(CapabilityRef contract) => contract.Id.Value + "@" + contract.Version;

        // デリゲートはキャッシュする。メソッドグループ変換は使うたびに割り当てが発生し、構築はホットパスのため
        private static readonly Comparison<MaterializedAttribute> _attributeOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private static readonly Comparison<MaterializedCapability> _capabilityOrder = MaterializedCapability.CompareCanonical;

        internal static ImmutableArray<T> SortUnique<T>(ImmutableArray<T> items, Comparison<T> comparison, string parameterName)
        {
            var span = items.AsSpan();
            var sortedAlready = true;
            for (var i = 1; i < span.Length; i++)
            {
                var order = comparison(span[i - 1], span[i]);
                if (order == 0)
                {
                    throw new ArgumentException("Duplicate entry.", parameterName);
                }

                if (order > 0)
                {
                    sortedAlready = false;
                    break;
                }
            }

            if (sortedAlready)
            {
                return items;
            }

            var copy = new T[span.Length];
            span.CopyTo(copy);
            Array.Sort(copy, comparison);
            for (var i = 1; i < copy.Length; i++)
            {
                if (comparison(copy[i - 1], copy[i]) == 0)
                {
                    throw new ArgumentException("Duplicate entry.", parameterName);
                }
            }

            return ImmutableArray.CreateRange(copy);
        }
    }

    public sealed class MaterializedSource : IEquatable<MaterializedSource>
    {
        public MaterializedSource(StateSourceKey key, StateSourceContractRef contract, ImmutableArray<NamedField> fields, ImmutableArray<string> redactedFieldNames, CoverageReason? omission)
        {
            if (key.IsDefault)
            {
                throw new ArgumentException("A materialized source requires a key.", nameof(key));
            }

            if (contract.IsDefault)
            {
                throw new ArgumentException("A materialized source requires a non-default contract.", nameof(contract));
            }

            if (omission.HasValue && omission.Value != CoverageReason.SourceUnavailable && omission.Value != CoverageReason.Stale && omission.Value != CoverageReason.UnsupportedContract)
            {
                throw new ArgumentException("A source omission is SourceUnavailable, Stale, or UnsupportedContract.", nameof(omission));
            }

            if (omission.HasValue && fields.Length > 0)
            {
                throw new ArgumentException("An omitted source carries no fields.", nameof(fields));
            }

            Key = key;
            Contract = contract;

            foreach (var field in fields)
            {
                if (field.IsDefault)
                {
                    throw new ArgumentException("Fields must be non-default.", nameof(fields));
                }
            }

            Fields = MaterializedNode.SortUnique(fields, static (left, right) => string.CompareOrdinal(left.Name, right.Name), nameof(fields));

            foreach (var name in redactedFieldNames)
            {
                ContractGrammar.ValidateIdentifier(name, nameof(redactedFieldNames));
            }

            RedactedFieldNames = MaterializedNode.SortUnique(redactedFieldNames, static (left, right) => string.CompareOrdinal(left, right), nameof(redactedFieldNames));

            var fieldSpan = Fields.AsSpan();
            var redactedSpan = RedactedFieldNames.AsSpan();
            var fieldIndex = 0;
            var redactedIndex = 0;
            while (fieldIndex < fieldSpan.Length && redactedIndex < redactedSpan.Length)
            {
                var order = string.CompareOrdinal(fieldSpan[fieldIndex].Name, redactedSpan[redactedIndex]);
                if (order == 0)
                {
                    throw new ArgumentException($"Field '{fieldSpan[fieldIndex].Name}' cannot be both present and redacted.", nameof(fields));
                }

                if (order < 0)
                {
                    fieldIndex++;
                }
                else
                {
                    redactedIndex++;
                }
            }

            Omission = omission;
        }

        public StateSourceKey Key { get; }

        public StateSourceContractRef Contract { get; }

        public ImmutableArray<NamedField> Fields { get; }

        public ImmutableArray<string> RedactedFieldNames { get; }

        public CoverageReason? Omission { get; }

        public bool Equals(MaterializedSource? other) => other != null && Key.Equals(other.Key) && Contract.Equals(other.Contract) && ContractGrammar.SequenceEquals(Fields, other.Fields) && ContractGrammar.SequenceEquals(RedactedFieldNames, other.RedactedFieldNames) && Nullable.Equals(Omission, other.Omission);

        public override bool Equals(object? obj) => Equals(obj as MaterializedSource);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Key.GetHashCode(), Contract.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Fields));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(RedactedFieldNames));
            return ContractGrammar.CombineHashes(hash, Omission.HasValue ? (int)Omission.Value + 1 : 0);
        }
    }

    public sealed class ObservationMaterialization
    {
        public ObservationMaterialization(ObservationBasis basis, ImmutableArray<MaterializedNode> nodes, ImmutableArray<MaterializedSource> sources, CoverageMap coverage)
        {
            Basis = basis ?? throw new ArgumentNullException(nameof(basis));
            Coverage = coverage ?? throw new ArgumentNullException(nameof(coverage));

            Nodes = MaterializedNode.SortUnique(nodes, static (left, right) => string.CompareOrdinal(left.Key.Value, right.Key.Value), nameof(nodes));
            Sources = MaterializedNode.SortUnique(sources, static (left, right) => string.CompareOrdinal(left.Key.Value, right.Key.Value), nameof(sources));
        }

        public ObservationBasis Basis { get; }

        public ImmutableArray<MaterializedNode> Nodes { get; }

        public ImmutableArray<MaterializedSource> Sources { get; }

        public CoverageMap Coverage { get; }
    }
}
