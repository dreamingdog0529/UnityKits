using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public readonly struct IngressPath : IEquatable<IngressPath>
    {
        private readonly string? _value;

        public IngressPath(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static IngressPath PhysicalInput => new IngressPath("PhysicalInput");

        public static IngressPath Accessibility => new IngressPath("Accessibility");

        public static IngressPath Replay => new IngressPath("Replay");

        public static IngressPath InProcessApi => new IngressPath("InProcessApi");

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default IngressPath carries no value.");

        public bool Equals(IngressPath other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is IngressPath other && Equals(other);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(IngressPath left, IngressPath right) => left.Equals(right);

        public static bool operator !=(IngressPath left, IngressPath right) => !left.Equals(right);
    }
}
