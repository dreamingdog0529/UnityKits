using System;
using System.Collections.Generic;
using System.Text;

namespace UnityKits.SignalRouter
{
    public abstract class StatePredicate
    {
        private StatePredicate() { }

        public abstract bool Evaluate(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents);

        internal abstract void WriteCanonical(StringBuilder builder);

        public string ToCanonicalString()
        {
            var builder = new StringBuilder();
            WriteCanonical(builder);
            return builder.ToString();
        }

        public static StatePredicate Equals(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, "=", value);

        public static StatePredicate NotEquals(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, "!=", value);

        public static StatePredicate GreaterThan(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, ">", value);

        public static StatePredicate GreaterThanOrEqual(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, ">=", value);

        public static StatePredicate LessThan(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, "<", value);

        public static StatePredicate LessThanOrEqual(string documentId, string field, StateValue value) => new ComparisonPredicate(documentId, field, "<=", value);

        public static StatePredicate And(StatePredicate left, StatePredicate right) => new BinaryPredicate("and", left, right);

        public static StatePredicate Or(StatePredicate left, StatePredicate right) => new BinaryPredicate("or", left, right);

        public static StatePredicate Not(StatePredicate inner) => new NotPredicate(inner);

        public static StatePredicate Always(bool value) => new ConstantPredicate(value);

        private static bool TryGet(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents, string documentId, string field, out StateValue value)
        {
            value = default;
            return documents != null && documents.TryGetValue(documentId, out var doc) && doc.TryGetValue(field, out value);
        }

        private static int? Compare(StateValue left, StateValue right)
        {
            if (left.Kind != right.Kind)
                return null;
            switch (left.Kind)
            {
                case StateFieldKind.Boolean:
                    return left.BooleanValue.CompareTo(right.BooleanValue);
                case StateFieldKind.Int32:
                case StateFieldKind.Int64:
                    return left.Int64Value.CompareTo(right.Int64Value);
                case StateFieldKind.Double:
                    return left.DoubleValue.CompareTo(right.DoubleValue);
                case StateFieldKind.String:
                    return string.CompareOrdinal(left.StringValue, right.StringValue);
                default:
                    return null;
            }
        }

        private sealed class ComparisonPredicate : StatePredicate
        {
            private readonly string _documentId;
            private readonly string _field;
            private readonly string _operator;
            private readonly StateValue _value;

            internal ComparisonPredicate(string documentId, string field, string op, StateValue value)
            {
                _documentId = documentId ?? throw new ArgumentNullException(nameof(documentId));
                _field = field ?? throw new ArgumentNullException(nameof(field));
                _operator = op;
                _value = value;
            }

            public override bool Evaluate(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents)
            {
                if (!TryGet(documents, _documentId, _field, out var actual))
                    return false;
                var comparison = Compare(actual, _value);
                if (comparison == null)
                    return false;
                switch (_operator)
                {
                    case "=":
                        return comparison.Value == 0;
                    case "!=":
                        return comparison.Value != 0;
                    case ">":
                        return comparison.Value > 0;
                    case ">=":
                        return comparison.Value >= 0;
                    case "<":
                        return comparison.Value < 0;
                    case "<=":
                        return comparison.Value <= 0;
                    default:
                        return false;
                }
            }

            internal override void WriteCanonical(StringBuilder builder)
            {
                builder.Append('(').Append(_documentId).Append('.').Append(_field).Append(' ').Append(_operator).Append(' ').Append(_value.Kind.ToString()).Append(':').Append(_value.CanonicalText()).Append(')');
            }
        }

        private sealed class BinaryPredicate : StatePredicate
        {
            private readonly string _operator;
            private readonly StatePredicate _left;
            private readonly StatePredicate _right;

            internal BinaryPredicate(string op, StatePredicate left, StatePredicate right)
            {
                _operator = op;
                _left = left ?? throw new ArgumentNullException(nameof(left));
                _right = right ?? throw new ArgumentNullException(nameof(right));
            }

            public override bool Evaluate(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents) => _operator == "and" ? _left.Evaluate(documents) && _right.Evaluate(documents) : _left.Evaluate(documents) || _right.Evaluate(documents);

            internal override void WriteCanonical(StringBuilder builder)
            {
                builder.Append('(').Append(_operator).Append(' ');
                _left.WriteCanonical(builder);
                builder.Append(' ');
                _right.WriteCanonical(builder);
                builder.Append(')');
            }
        }

        private sealed class NotPredicate : StatePredicate
        {
            private readonly StatePredicate _inner;

            internal NotPredicate(StatePredicate inner)
            {
                _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            }

            public override bool Evaluate(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents) => !_inner.Evaluate(documents);

            internal override void WriteCanonical(StringBuilder builder)
            {
                builder.Append("(not ");
                _inner.WriteCanonical(builder);
                builder.Append(')');
            }
        }

        private sealed class ConstantPredicate : StatePredicate
        {
            private readonly bool _value;

            internal ConstantPredicate(bool value)
            {
                _value = value;
            }

            public override bool Evaluate(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents) => _value;

            internal override void WriteCanonical(StringBuilder builder) => builder.Append(_value ? "(true)" : "(false)");
        }
    }
}
