using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public sealed class PredicateEvaluationResult
    {
        public PredicateEvaluationResult(
            PredicateEvaluationOutcome outcome,
            ValueArray<ClauseEvaluation> clauses
        )
        {
            Outcome = outcome;
            Clauses = clauses;
        }

        public PredicateEvaluationOutcome Outcome { get; }

        public ValueArray<ClauseEvaluation> Clauses { get; }
    }

    public static class PredicateEvaluator
    {
        public static UnevaluableReason EvaluationBudgetExceeded =>
            new UnevaluableReason("EvaluationBudgetExceeded");

        public static PredicateEvaluationResult Evaluate(
            PredicateDefinition definition,
            IObservationLookup lookup,
            PredicateStructuralBounds bounds
        )
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (lookup == null)
            {
                throw new ArgumentNullException(nameof(lookup));
            }

            if (bounds.IsDefault)
            {
                throw new ArgumentException("Bounds must be non-default.", nameof(bounds));
            }

            var budget = new StepBudget(bounds.MaxEvaluationSteps);
            var clauseReports = new List<ClauseEvaluation>();
            var verdict = Verdict.True();
            foreach (var clause in definition.Clauses)
            {
                var clauseVerdict = EvaluateExpression(clause.Expression, lookup, budget);
                clauseReports.Add(
                    new ClauseEvaluation(clause.Id.Value, "true", clauseVerdict.Render())
                );
                verdict = Verdict.And(verdict, clauseVerdict);
            }

            return new PredicateEvaluationResult(
                verdict.ToOutcome(),
                ValueArray<ClauseEvaluation>.From(clauseReports)
            );
        }

        private static Verdict EvaluateExpression(
            PredicateExpression expression,
            IObservationLookup lookup,
            StepBudget budget
        )
        {
            if (!budget.TrySpend())
            {
                return Verdict.Unevaluable(EvaluationBudgetExceeded);
            }

            switch (expression)
            {
                case ExistsExpression exists:
                {
                    var answer = lookup.Lookup(exists.Path);
                    switch (answer.Kind)
                    {
                        case FieldLookupKind.Present:
                            return Verdict.Of(answer.Value.Kind != FieldValueKind.Null);
                        case FieldLookupKind.Absent:
                            return Verdict.Of(false);
                        default:
                            return Verdict.Unevaluable(answer.ToUnevaluable());
                    }
                }

                case ComparisonExpression comparison:
                {
                    if (comparison.Operand.Kind == PredicateOperandKind.SecretReference)
                    {
                        return Verdict.Unevaluable(UnevaluableReason.Redacted);
                    }

                    var answer = lookup.Lookup(comparison.Path);
                    switch (answer.Kind)
                    {
                        case FieldLookupKind.Present:
                            return CompareValue(
                                answer.Value,
                                comparison.Operator,
                                comparison.Operand.Literal
                            );
                        case FieldLookupKind.Absent:
                            // 不在のフィールドは値を持ちません。等しいかどうかは偽で、等しくないかどうかは
                            // 真です。順序については、並べるものがありません。
                            return Verdict.Of(comparison.Operator == ComparisonOperator.Ne);
                        default:
                            return Verdict.Unevaluable(answer.ToUnevaluable());
                    }
                }

                case StringMatchExpression match:
                {
                    if (match.Operand.Kind == PredicateOperandKind.SecretReference)
                    {
                        return Verdict.Unevaluable(UnevaluableReason.Redacted);
                    }

                    var answer = lookup.Lookup(match.Path);
                    switch (answer.Kind)
                    {
                        case FieldLookupKind.Present
                            when answer.Value.Kind == FieldValueKind.String:
                        {
                            var subject = answer.Value.AsString;
                            var operand = match.Operand.Literal.AsString;
                            switch (match.Match)
                            {
                                case StringMatchKind.Prefix:
                                    return Verdict.Of(
                                        subject.StartsWith(operand, StringComparison.Ordinal)
                                    );
                                case StringMatchKind.Suffix:
                                    return Verdict.Of(
                                        subject.EndsWith(operand, StringComparison.Ordinal)
                                    );
                                case StringMatchKind.Contains:
                                    return Verdict.Of(
                                        subject.Contains(operand, StringComparison.Ordinal)
                                    );
                                default:
                                    throw new InvalidOperationException(
                                        "Unknown string-match kind; construction validates the allowlist."
                                    );
                            }
                        }

                        case FieldLookupKind.Present:
                        case FieldLookupKind.Absent:
                            return Verdict.Of(false);
                        default:
                            return Verdict.Unevaluable(answer.ToUnevaluable());
                    }
                }

                case CountExpression count:
                {
                    var answer = lookup.CountCollection(count.Path);
                    switch (answer.Kind)
                    {
                        case FieldLookupKind.Present:
                            return CompareOrdered(
                                ((long)answer.Count).CompareTo(count.Operand),
                                count.Operator
                            );
                        case FieldLookupKind.Absent:
                            return CompareOrdered(0L.CompareTo(count.Operand), count.Operator);
                        default:
                            return Verdict.Unevaluable(answer.ToUnevaluable());
                    }
                }

                case BooleanExpression boolean:
                {
                    var combined =
                        boolean.Operator == BooleanOperator.And ? Verdict.True() : Verdict.False();
                    foreach (var operand in boolean.Operands)
                    {
                        var next = EvaluateExpression(operand, lookup, budget);
                        combined =
                            boolean.Operator == BooleanOperator.And
                                ? Verdict.And(combined, next)
                                : Verdict.Or(combined, next);
                    }

                    return combined;
                }

                case NotExpression not:
                    return Verdict.Not(EvaluateExpression(not.Operand, lookup, budget));

                default:
                    throw new InvalidOperationException(
                        $"Unknown expression type {expression.GetType().Name}."
                    );
            }
        }

        private static Verdict CompareValue(
            FieldValue value,
            ComparisonOperator @operator,
            FieldValue operand
        )
        {
            if (value.Kind == FieldValueKind.Null)
            {
                // Null は比べられる値を持ちません。何とも等しくなく、どこにも順序付きません。
                return Verdict.Of(@operator == ComparisonOperator.Ne);
            }

            if (value.Kind != operand.Kind)
            {
                // Null は比べられる値を持ちません。何とも等しくなく、順序を付ける先もありません。
                return Verdict.Unevaluable(UnevaluableReason.UnsupportedContract);
            }

            switch (value.Kind)
            {
                case FieldValueKind.Boolean:
                    return @operator == ComparisonOperator.Eq
                        ? Verdict.Of(value.AsBoolean == operand.AsBoolean)
                        : Verdict.Of(value.AsBoolean != operand.AsBoolean);
                case FieldValueKind.String:
                    return CompareOrdered(
                        string.CompareOrdinal(value.AsString, operand.AsString),
                        @operator
                    );
                case FieldValueKind.Integer:
                    return CompareOrdered(value.AsInteger.CompareTo(operand.AsInteger), @operator);
                default:
                    return CompareOrdered(value.AsFloat.CompareTo(operand.AsFloat), @operator);
            }
        }

        private static Verdict CompareOrdered(int comparison, ComparisonOperator @operator)
        {
            switch (@operator)
            {
                case ComparisonOperator.Eq:
                    return Verdict.Of(comparison == 0);
                case ComparisonOperator.Ne:
                    return Verdict.Of(comparison != 0);
                case ComparisonOperator.Lt:
                    return Verdict.Of(comparison < 0);
                case ComparisonOperator.Le:
                    return Verdict.Of(comparison <= 0);
                case ComparisonOperator.Gt:
                    return Verdict.Of(comparison > 0);
                case ComparisonOperator.Ge:
                    return Verdict.Of(comparison >= 0);
                default:
                    throw new InvalidOperationException(
                        "Unknown comparison operator; construction validates the allowlist."
                    );
            }
        }

        private sealed class StepBudget
        {
            private int _remaining;

            internal StepBudget(int steps)
            {
                _remaining = steps;
            }

            internal bool TrySpend()
            {
                if (_remaining <= 0)
                {
                    return false;
                }

                _remaining--;
                return true;
            }
        }

        private readonly struct Verdict
        {
            private const int TrueState = 1;
            private const int FalseState = 0;
            private const int UnevaluableState = 2;

            private readonly int _state;
            private readonly UnevaluableReason _reason;

            private Verdict(int state, UnevaluableReason reason)
            {
                this._state = state;
                this._reason = reason;
            }

            internal static Verdict True() => new Verdict(TrueState, default);

            internal static Verdict False() => new Verdict(FalseState, default);

            internal static Verdict Of(bool value) => value ? True() : False();

            internal static Verdict Unevaluable(UnevaluableReason reason) =>
                new Verdict(UnevaluableState, reason);

            internal static Verdict And(Verdict left, Verdict right)
            {
                if (left._state == FalseState || right._state == FalseState)
                {
                    return False();
                }

                if (left._state == UnevaluableState)
                {
                    return left;
                }

                return right;
            }

            internal static Verdict Or(Verdict left, Verdict right)
            {
                if (left._state == TrueState || right._state == TrueState)
                {
                    return True();
                }

                if (left._state == UnevaluableState)
                {
                    return left;
                }

                return right;
            }

            internal static Verdict Not(Verdict operand)
            {
                if (operand._state == UnevaluableState)
                {
                    return operand;
                }

                return operand._state == TrueState ? False() : True();
            }

            internal string Render()
            {
                switch (_state)
                {
                    case TrueState:
                        return "true";
                    case FalseState:
                        return "false";
                    default:
                        return $"unevaluable:{_reason}";
                }
            }

            internal PredicateEvaluationOutcome ToOutcome()
            {
                switch (_state)
                {
                    case TrueState:
                        return PredicateEvaluationOutcome.Satisfied;
                    case FalseState:
                        return PredicateEvaluationOutcome.False;
                    default:
                        return PredicateEvaluationOutcome.Unevaluable(_reason);
                }
            }
        }
    }
}
