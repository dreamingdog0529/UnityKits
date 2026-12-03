using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class CapabilityDescriptor
    {
        public CapabilityDescriptor(CapabilityRef capability, ArgumentSchema arguments, PredicateDefinition? precondition, CompletionProfileRef completionProfile, PredicateDefinition? postcondition = null)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Descriptor requires a non-default capability reference.", nameof(capability));
            }

            if (completionProfile.IsDefault)
            {
                throw new ArgumentException("Descriptor requires a non-default completion profile.", nameof(completionProfile));
            }

            Capability = capability;
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            Precondition = precondition;
            CompletionProfile = completionProfile;
            Postcondition = postcondition;
        }

        public CapabilityRef Capability { get; }

        public ArgumentSchema Arguments { get; }

        public PredicateDefinition? Precondition { get; }

        public CompletionProfileRef CompletionProfile { get; }

        public PredicateDefinition? Postcondition { get; }
    }
}
