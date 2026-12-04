using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityKits.SignalRouter;

namespace UnityKits.SignalRouter.Predicates
{
    public static class PredicateCanonicalizer
    {
        private const char FieldSeparator = '\u001f';
        private const char RecordSeparator = '\u001e';

        public static Digest DigestOf(PredicateDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var builder = new StringBuilder();
            for (var i = 0; i < definition.Clauses.Length; i++)
            {
                var clause = definition.Clauses[i];
                AppendFramed(builder, clause.Id.Value);
                builder.Append(FieldSeparator);
                AppendExpression(builder, clause.Expression);
                builder.Append(RecordSeparator);
            }

            return Sha256Digest(builder.ToString());
        }

        public static Digest SemanticDigestOf(RecordedPredicateDescriptor predicate, Digest operands)
        {
            if (predicate.IsDefault)
            {
                throw new ArgumentException("A non-default predicate descriptor is required.", nameof(predicate));
            }

            if (operands.IsDefault)
            {
                throw new ArgumentException("A non-default operand digest is required.", nameof(operands));
            }

            var builder = new StringBuilder();
            builder.Append("predicate").Append(FieldSeparator);
            AppendFramed(builder, predicate.Id);
            builder.Append(FieldSeparator).Append(predicate.Version).Append(RecordSeparator).Append("operands").Append(FieldSeparator).Append(operands.ToHex());
            return Sha256Digest(builder.ToString());
        }

        private static void AppendExpression(StringBuilder builder, PredicateExpression expression)
        {
            switch (expression)
            {
                case ExistsExpression exists:
                    builder.Append("exists").Append(FieldSeparator);
                    AppendFramed(builder, exists.Path.Value);
                    break;
                case ComparisonExpression comparison:
                    builder.Append("cmp").Append(FieldSeparator);
                    AppendFramed(builder, comparison.Path.Value);
                    builder.Append(FieldSeparator).Append(OperatorTag(comparison.Operator)).Append(FieldSeparator);
                    AppendOperand(builder, comparison.Operand);
                    break;
                case StringMatchExpression match:
                    builder.Append("match").Append(FieldSeparator);
                    AppendFramed(builder, match.Path.Value);
                    builder
                        .Append(FieldSeparator)
                        .Append(
                            match.Match switch
                            {
                                StringMatchKind.Contains => "contains",
                                StringMatchKind.Prefix => "prefix",
                                _ => "suffix",
                            }
                        )
                        .Append(FieldSeparator);
                    AppendOperand(builder, match.Operand);
                    break;
                case CountExpression count:
                    builder.Append("count").Append(FieldSeparator);
                    AppendFramed(builder, count.Path.Value);
                    builder.Append(FieldSeparator).Append(OperatorTag(count.Operator)).Append(FieldSeparator).Append(count.Operand.ToString(CultureInfo.InvariantCulture));
                    break;
                case BooleanExpression boolean:
                    builder.Append(boolean.Operator == BooleanOperator.And ? "and" : "or").Append(FieldSeparator).Append(boolean.Operands.Length.ToString(CultureInfo.InvariantCulture));
                    for (var i = 0; i < boolean.Operands.Length; i++)
                    {
                        builder.Append(FieldSeparator);
                        AppendExpression(builder, boolean.Operands[i]);
                    }

                    break;
                case NotExpression not:
                    builder.Append("not").Append(FieldSeparator);
                    AppendExpression(builder, not.Operand);
                    break;
                default:
                    throw new ArgumentException("Unknown predicate expression kind.", nameof(expression));
            }
        }

        private static void AppendOperand(StringBuilder builder, PredicateOperand operand)
        {
            if (operand.Kind == PredicateOperandKind.SecretReference)
            {
                builder.Append("secret").Append(FieldSeparator);
                AppendFramed(builder, operand.Secret.Value);
                return;
            }

            builder
                .Append(
                    operand.Kind switch
                    {
                        PredicateOperandKind.String => "s",
                        PredicateOperandKind.Integer => "i",
                        PredicateOperandKind.Boolean => "b",
                        _ => "f",
                    }
                )
                .Append(FieldSeparator);
            AppendFramed(builder, operand.Kind == PredicateOperandKind.Float ? BitConverter.DoubleToInt64Bits(operand.Literal.AsFloat).ToString("x16", CultureInfo.InvariantCulture) : operand.Literal.ToString());
        }

        private static string OperatorTag(ComparisonOperator value) =>
            value switch
            {
                ComparisonOperator.Eq => "eq",
                ComparisonOperator.Ne => "ne",
                ComparisonOperator.Lt => "lt",
                ComparisonOperator.Le => "le",
                ComparisonOperator.Gt => "gt",
                _ => "ge",
            };

        private static void AppendFramed(StringBuilder builder, string text)
        {
            builder.Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(text);
        }

        private static Digest Sha256Digest(string material)
        {
            using var sha = SHA256.Create();
            return Digest.From(sha.ComputeHash(Encoding.UTF8.GetBytes(material)));
        }
    }
}
