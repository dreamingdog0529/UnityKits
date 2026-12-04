using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class ObservedAttribute : IEquatable<ObservedAttribute>
    {
        public ObservedAttribute(string name, FieldValue value, bool redacted = false)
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

        public bool Equals(ObservedAttribute? other) => other != null && string.Equals(Name, other.Name, StringComparison.Ordinal) && Value.Equals(other.Value) && Redacted == other.Redacted;

        public override bool Equals(object? obj) => Equals(obj as ObservedAttribute);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Name), Value.GetHashCode());
            return ContractGrammar.CombineHashes(hash, Redacted ? 1 : 0);
        }
    }

    public sealed class ObservedCapability : IEquatable<ObservedCapability>
    {
        public static int CompareCanonical(ObservedCapability left, ObservedCapability right)
        {
            if (left == null)
            {
                throw new ArgumentNullException(nameof(left));
            }

            if (right == null)
            {
                throw new ArgumentNullException(nameof(right));
            }

            return left.Capability.CompareTo(right.Capability);
        }

        public ObservedCapability(CapabilityId capability, bool available = true)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("An observed capability requires a non-default capability.", nameof(capability));
            }

            Capability = capability;
            Available = available;
        }

        public CapabilityId Capability { get; }

        public bool Available { get; }

        public bool Equals(ObservedCapability? other) => other != null && Capability.Equals(other.Capability) && Available == other.Available;

        public override bool Equals(object? obj) => Equals(obj as ObservedCapability);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Capability.GetHashCode(), Available ? 1 : 0);
    }

    public sealed class ObservedNode : IEquatable<ObservedNode>
    {
        // デリゲートはキャッシュする。メソッドグループ変換は使うたびに割り当てが発生し、構築はホットパスのため
        private static readonly Comparison<ObservedAttribute> _attributeOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private static readonly Comparison<ObservedCapability> _capabilityOrder = ObservedCapability.CompareCanonical;

        public ObservedNode(string key, NodeRole role, string? parent, ImmutableArray<ObservedAttribute> attributes, ImmutableArray<ObservedCapability> capabilities, int visibleChildCount)
        {
            Key = ContractGrammar.ValidateIdentifier(key, nameof(key));

            if (role.IsDefault)
            {
                throw new ArgumentException("An observed node requires a role.", nameof(role));
            }

            if (parent != null)
            {
                ContractGrammar.ValidateIdentifier(parent, nameof(parent));
            }

            if (visibleChildCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(visibleChildCount));
            }

            Role = role;
            Parent = parent;
            Attributes = SortUnique(attributes, _attributeOrder, nameof(attributes));
            Capabilities = SortUnique(capabilities, _capabilityOrder, nameof(capabilities));
            VisibleChildCount = visibleChildCount;
        }

        public string Key { get; }

        public NodeRole Role { get; }

        public string? Parent { get; }

        public ImmutableArray<ObservedAttribute> Attributes { get; }

        public ImmutableArray<ObservedCapability> Capabilities { get; }

        public int VisibleChildCount { get; }

        public bool Equals(ObservedNode? other) =>
            other != null
            && string.Equals(Key, other.Key, StringComparison.Ordinal)
            && Role.Equals(other.Role)
            && string.Equals(Parent, other.Parent, StringComparison.Ordinal)
            && ContractGrammar.SequenceEquals(Attributes, other.Attributes)
            && ContractGrammar.SequenceEquals(Capabilities, other.Capabilities)
            && VisibleChildCount == other.VisibleChildCount;

        public override bool Equals(object? obj) => Equals(obj as ObservedNode);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Key), Role.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Parent == null ? 0 : StringComparer.Ordinal.GetHashCode(Parent));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Attributes));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Capabilities));
            return ContractGrammar.CombineHashes(hash, VisibleChildCount);
        }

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

    public sealed class ObservedSource : IEquatable<ObservedSource>
    {
        private static readonly Comparison<NamedField> _fieldOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);
        private static readonly Comparison<string> _stringOrder = static (left, right) => string.CompareOrdinal(left, right);

        public ObservedSource(string key, string contractId, ImmutableArray<NamedField> fields, ImmutableArray<string> redactedFieldNames, CoverageReason? omission = null, string contractVersion = ContractGrammar.DefaultVersion)
        {
            Key = ContractGrammar.ValidateIdentifier(key, nameof(key));
            ContractId = ContractGrammar.ValidateIdentifier(contractId, nameof(contractId));
            ContractVersion = ContractGrammar.ValidateVersion(contractVersion, nameof(contractVersion));

            if (omission.HasValue && omission.Value != CoverageReason.SourceUnavailable && omission.Value != CoverageReason.Stale && omission.Value != CoverageReason.UnsupportedContract)
            {
                throw new ArgumentException("A source omission is SourceUnavailable, Stale, or UnsupportedContract.", nameof(omission));
            }

            if (omission.HasValue && fields.Length > 0)
            {
                throw new ArgumentException("An omitted source carries no fields.", nameof(fields));
            }

            foreach (var field in fields)
            {
                if (field.IsDefault)
                {
                    throw new ArgumentException("Fields must be non-default.", nameof(fields));
                }
            }

            Fields = ObservedNode.SortUnique(fields, _fieldOrder, nameof(fields));

            foreach (var name in redactedFieldNames)
            {
                ContractGrammar.ValidateIdentifier(name, nameof(redactedFieldNames));
            }

            RedactedFieldNames = ObservedNode.SortUnique(redactedFieldNames, _stringOrder, nameof(redactedFieldNames));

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

        public string Key { get; }

        public string ContractId { get; }

        public string ContractVersion { get; }

        public ImmutableArray<NamedField> Fields { get; }

        public ImmutableArray<string> RedactedFieldNames { get; }

        public CoverageReason? Omission { get; }

        public bool Equals(ObservedSource? other) =>
            other != null
            && string.Equals(Key, other.Key, StringComparison.Ordinal)
            && string.Equals(ContractId, other.ContractId, StringComparison.Ordinal)
            && string.Equals(ContractVersion, other.ContractVersion, StringComparison.Ordinal)
            && ContractGrammar.SequenceEquals(Fields, other.Fields)
            && ContractGrammar.SequenceEquals(RedactedFieldNames, other.RedactedFieldNames)
            && Nullable.Equals(Omission, other.Omission);

        public override bool Equals(object? obj) => Equals(obj as ObservedSource);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Key), StringComparer.Ordinal.GetHashCode(ContractId));
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(ContractVersion));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Fields));
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(RedactedFieldNames));
            return ContractGrammar.CombineHashes(hash, Omission.HasValue ? (int)Omission.Value + 1 : 0);
        }
    }

    public sealed class ObservationSnapshot : IEquatable<ObservationSnapshot>
    {
        private static readonly Comparison<ObservedNode> _nodeOrder = static (left, right) => string.CompareOrdinal(left.Key, right.Key);
        private static readonly Comparison<ObservedSource> _sourceOrder = static (left, right) => string.CompareOrdinal(left.Key, right.Key);

        public ObservationSnapshot(ObservationBasis basis, ImmutableArray<ObservedNode> nodes, ImmutableArray<ObservedSource> sources, CoverageMap coverage, Digest contentDigest = default)
        {
            Basis = basis ?? throw new ArgumentNullException(nameof(basis));
            Coverage = coverage ?? throw new ArgumentNullException(nameof(coverage));
            Nodes = ObservedNode.SortUnique(nodes, _nodeOrder, nameof(nodes));
            Sources = ObservedNode.SortUnique(sources, _sourceOrder, nameof(sources));
            ContentDigest = contentDigest;
        }

        public ObservationBasis Basis { get; }

        public ImmutableArray<ObservedNode> Nodes { get; }

        public ImmutableArray<ObservedSource> Sources { get; }

        public CoverageMap Coverage { get; }

        public Digest ContentDigest { get; }

        public bool IsAddressed => !ContentDigest.IsDefault;

        public ObservationSnapshot WithContentDigest(Digest contentDigest) => new ObservationSnapshot(Basis, Nodes, Sources, Coverage, contentDigest);

        public bool Equals(ObservationSnapshot? other) =>
            other != null
            && Basis.Equals(other.Basis)
            && ContentDigest.Equals(other.ContentDigest)
            && Coverage.Equals(other.Coverage)
            && ContractGrammar.SequenceEquals(Nodes, other.Nodes)
            && ContractGrammar.SequenceEquals(Sources, other.Sources);

        public override bool Equals(object? obj) => Equals(obj as ObservationSnapshot);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Basis.GetHashCode(), ContentDigest.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Coverage.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Nodes));
            return ContractGrammar.CombineHashes(hash, ContractGrammar.SequenceHash(Sources));
        }

        public override string ToString() => IsAddressed ? $"{Basis} [{ContentDigest}]" : $"{Basis} [unaddressed]";
    }
}
