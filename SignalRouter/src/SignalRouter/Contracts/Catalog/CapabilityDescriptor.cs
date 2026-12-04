using System;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class CapabilityDescriptor
    {
        public const string DefaultCompletionProfile = "Applied";

        public CapabilityDescriptor(CapabilityId capability, ArgumentSchema? arguments = null, PredicateDefinition? precondition = null, string? completionProfile = null, PredicateDefinition? postcondition = null, string version = ContractGrammar.DefaultVersion)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Descriptor requires a non-default capability.", nameof(capability));
            }

            Capability = capability;
            Arguments = arguments ?? ArgumentSchema.Empty;
            Precondition = precondition;
            CompletionProfile = completionProfile == null ? DefaultCompletionProfile : ContractGrammar.ValidateIdentifier(completionProfile, nameof(completionProfile));
            Postcondition = postcondition;
            Version = ContractGrammar.ValidateVersion(version, nameof(version));
        }

        public CapabilityId Capability { get; }

        public string Version { get; }

        public ArgumentSchema Arguments { get; }

        public PredicateDefinition? Precondition { get; }

        public string CompletionProfile { get; }

        public PredicateDefinition? Postcondition { get; }
    }
}
