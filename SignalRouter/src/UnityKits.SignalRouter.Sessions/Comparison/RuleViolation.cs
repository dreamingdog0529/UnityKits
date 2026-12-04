using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public enum ShapeRule
    {
        R1,

        R2,

        R3,

        R4,

        R5,
    }

    public sealed class RuleViolation : IEquatable<RuleViolation>
    {
        public RuleViolation(ShapeRule rule, string description, OperationId? request = null, OperationId? operation = null)
        {
            Rule = rule;
            Description = ContractGrammar.ValidateIdentifier(description, nameof(description));
            Request = request;
            Operation = operation;
        }

        public ShapeRule Rule { get; }

        public string Description { get; }

        public OperationId? Request { get; }

        public OperationId? Operation { get; }

        public bool Equals(RuleViolation? other) => other != null && Rule == other.Rule && string.Equals(Description, other.Description, StringComparison.Ordinal) && Nullable.Equals(Request, other.Request) && Nullable.Equals(Operation, other.Operation);

        public override bool Equals(object? obj) => Equals(obj as RuleViolation);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Rule, StringComparer.Ordinal.GetHashCode(Description));
            hash = ContractGrammar.CombineHashes(hash, Request?.GetHashCode() ?? 0);
            return ContractGrammar.CombineHashes(hash, Operation?.GetHashCode() ?? 0);
        }

        public override string ToString() => $"{Rule}: {Description}";
    }
}
