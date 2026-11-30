using System;

namespace SignalRouter.Contracts
{
    public sealed class CapabilityContractDescriptor
    {
        public CapabilityContractDescriptor(
            CapabilityContractRef contract,
            ArgumentSchema arguments,
            PredicateDefinition? precondition,
            CompletionProfileRef completionProfile,
            PredicateDefinition? postcondition = null
        )
        {
            if (contract.IsDefault)
            {
                throw new ArgumentException(
                    "Descriptor requires a non-default contract reference.",
                    nameof(contract)
                );
            }

            if (completionProfile.IsDefault)
            {
                throw new ArgumentException(
                    "Descriptor requires a non-default completion profile.",
                    nameof(completionProfile)
                );
            }

            Contract = contract;
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            Precondition = precondition;
            CompletionProfile = completionProfile;
            Postcondition = postcondition;
        }

        public CapabilityContractRef Contract { get; }

        public ArgumentSchema Arguments { get; }

        public PredicateDefinition? Precondition { get; }

        public CompletionProfileRef CompletionProfile { get; }

        public PredicateDefinition? Postcondition { get; }
    }
}
