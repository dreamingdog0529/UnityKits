using System;

namespace SignalRouter.Contracts
{
    public enum ViewFamily
    {
        Agent,
        Record,
    }

    public sealed class ViewContractDescriptor
    {
        public ViewContractDescriptor(
            ViewContractRef contract,
            ViewFamily family,
            string scope,
            int maxNodes,
            int maxFieldBytes,
            bool includeKeylessNodes
        )
        {
            if (contract.IsDefault)
            {
                throw new ArgumentException(
                    "A view contract descriptor requires a non-default contract.",
                    nameof(contract)
                );
            }

            if (maxNodes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxNodes),
                    "MaxNodes is at least one."
                );
            }

            if (maxFieldBytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxFieldBytes),
                    "MaxFieldBytes is at least one."
                );
            }

            if (family == ViewFamily.Record && includeKeylessNodes)
            {
                throw new ArgumentException(
                    "A Record-family view MUST exclude keyless nodes (semantic-model.md 3.2).",
                    nameof(includeKeylessNodes)
                );
            }

            Contract = contract;
            Family = family;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            MaxNodes = maxNodes;
            MaxFieldBytes = maxFieldBytes;
            IncludeKeylessNodes = includeKeylessNodes;
        }

        public ViewContractRef Contract { get; }

        public ViewFamily Family { get; }

        public string Scope { get; }

        public int MaxNodes { get; }

        public int MaxFieldBytes { get; }

        public bool IncludeKeylessNodes { get; }

        public const string RootScope = "root";
    }
}
