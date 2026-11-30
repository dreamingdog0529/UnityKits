using System;

namespace SignalRouter.Contracts
{
    public enum ComparisonOperator
    {
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
    }

    public enum StringMatchKind
    {
        Prefix,
        Suffix,
        Contains,
    }

    public enum BooleanOperator
    {
        And,
        Or,
    }

    public abstract class PredicateExpression
    {
        private protected PredicateExpression() { }

        public abstract int NodeCount { get; }

        public abstract int Depth { get; }
    }

    public sealed class ExistsExpression : PredicateExpression
    {
        public ExistsExpression(FieldPath path)
        {
            if (path.IsDefault)
            {
                throw new ArgumentException("Exists requires a non-default path.", nameof(path));
            }

            Path = path;
        }

        public FieldPath Path { get; }

        public override int NodeCount => 1;

        public override int Depth => 1;
    }

    public sealed class ComparisonExpression : PredicateExpression
    {
        public ComparisonExpression(
            FieldPath path,
            ComparisonOperator @operator,
            PredicateOperand operand
        )
        {
            if (path.IsDefault)
            {
                throw new ArgumentException(
                    "Comparison requires a non-default path.",
                    nameof(path)
                );
            }

            if (@operator < ComparisonOperator.Eq || @operator > ComparisonOperator.Ge)
            {
                throw new ArgumentException(
                    "Unknown comparison operator; the allowlist is closed.",
                    nameof(@operator)
                );
            }

            if (operand.IsDefault)
            {
                throw new ArgumentException(
                    "Comparison requires a non-default operand.",
                    nameof(operand)
                );
            }

            if (
                operand.Kind == PredicateOperandKind.Boolean
                && @operator != ComparisonOperator.Eq
                && @operator != ComparisonOperator.Ne
            )
            {
                throw new ArgumentException(
                    "Boolean operands support only equality comparison.",
                    nameof(@operator)
                );
            }

            Path = path;
            Operator = @operator;
            Operand = operand;
        }

        public FieldPath Path { get; }

        public ComparisonOperator Operator { get; }

        public PredicateOperand Operand { get; }

        public override int NodeCount => 1;

        public override int Depth => 1;
    }

    public sealed class StringMatchExpression : PredicateExpression
    {
        public StringMatchExpression(
            FieldPath path,
            StringMatchKind match,
            PredicateOperand operand
        )
        {
            if (path.IsDefault)
            {
                throw new ArgumentException(
                    "StringMatch requires a non-default path.",
                    nameof(path)
                );
            }

            if (match < StringMatchKind.Prefix || match > StringMatchKind.Contains)
            {
                throw new ArgumentException(
                    "Unknown string-match kind; the allowlist is closed.",
                    nameof(match)
                );
            }

            if (
                operand.Kind != PredicateOperandKind.String
                && operand.Kind != PredicateOperandKind.SecretReference
            )
            {
                throw new ArgumentException(
                    "StringMatch requires a string or secret operand.",
                    nameof(operand)
                );
            }

            Path = path;
            Match = match;
            Operand = operand;
        }

        public FieldPath Path { get; }

        public StringMatchKind Match { get; }

        public PredicateOperand Operand { get; }

        public override int NodeCount => 1;

        public override int Depth => 1;
    }

    public sealed class CountExpression : PredicateExpression
    {
        public CountExpression(FieldPath path, ComparisonOperator @operator, long operand)
        {
            if (path.IsDefault)
            {
                throw new ArgumentException("Count requires a non-default path.", nameof(path));
            }

            if (@operator < ComparisonOperator.Eq || @operator > ComparisonOperator.Ge)
            {
                throw new ArgumentException(
                    "Unknown comparison operator; the allowlist is closed.",
                    nameof(@operator)
                );
            }

            if (operand < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(operand),
                    "Count operand must not be negative."
                );
            }

            Path = path;
            Operator = @operator;
            Operand = operand;
        }

        public FieldPath Path { get; }

        public ComparisonOperator Operator { get; }

        public long Operand { get; }

        public override int NodeCount => 1;

        public override int Depth => 1;
    }

    public sealed class BooleanExpression : PredicateExpression
    {
        public BooleanExpression(
            BooleanOperator @operator,
            ValueArray<PredicateExpression> operands
        )
        {
            if (operands.Count < 2)
            {
                throw new ArgumentException(
                    "Boolean composition requires at least two operands.",
                    nameof(operands)
                );
            }

            if (@operator < BooleanOperator.And || @operator > BooleanOperator.Or)
            {
                throw new ArgumentException(
                    "Unknown boolean operator; the allowlist is closed.",
                    nameof(@operator)
                );
            }

            Operator = @operator;
            Operands = operands;
        }

        public BooleanOperator Operator { get; }

        public ValueArray<PredicateExpression> Operands { get; }

        public override int NodeCount
        {
            get
            {
                var count = 1;
                foreach (var operand in Operands)
                {
                    count += operand.NodeCount;
                }

                return count;
            }
        }

        public override int Depth
        {
            get
            {
                var deepest = 0;
                foreach (var operand in Operands)
                {
                    if (operand.Depth > deepest)
                    {
                        deepest = operand.Depth;
                    }
                }

                return deepest + 1;
            }
        }
    }

    public sealed class NotExpression : PredicateExpression
    {
        public NotExpression(PredicateExpression operand)
        {
            Operand = operand ?? throw new ArgumentNullException(nameof(operand));
        }

        public PredicateExpression Operand { get; }

        public override int NodeCount => 1 + Operand.NodeCount;

        public override int Depth => 1 + Operand.Depth;
    }
}
