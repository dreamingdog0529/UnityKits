using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public sealed class PredicateClause
    {
        public PredicateClause(ClauseId id, PredicateExpression expression)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("A clause requires a non-default id.", nameof(id));
            }

            Id = id;
            Expression = expression ?? throw new ArgumentNullException(nameof(expression));
        }

        public ClauseId Id { get; }

        public PredicateExpression Expression { get; }
    }

    public sealed class PredicateDefinition
    {
        public PredicateDefinition(ValueArray<PredicateClause> clauses)
        {
            if (clauses.Count == 0)
            {
                throw new ArgumentException(
                    "A predicate requires at least one clause.",
                    nameof(clauses)
                );
            }

            var seen = new HashSet<ClauseId>();
            foreach (var clause in clauses)
            {
                if (!seen.Add(clause.Id))
                {
                    throw new ArgumentException(
                        "Clause ids must be unique within a predicate.",
                        nameof(clauses)
                    );
                }
            }

            Clauses = clauses;
        }

        public ValueArray<PredicateClause> Clauses { get; }

        public int NodeCount
        {
            get
            {
                var count = 0;
                foreach (var clause in Clauses)
                {
                    count += clause.Expression.NodeCount;
                }

                return count;
            }
        }

        public int Depth
        {
            get
            {
                var deepest = 0;
                foreach (var clause in Clauses)
                {
                    if (clause.Expression.Depth > deepest)
                    {
                        deepest = clause.Expression.Depth;
                    }
                }

                return deepest;
            }
        }
    }
}
