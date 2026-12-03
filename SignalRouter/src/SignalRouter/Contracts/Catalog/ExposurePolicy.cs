using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class ExposurePolicy
    {
        public ExposurePolicy(ImmutableArray<SecurityDomainId> visibleTo)
        {
            VisibleTo = visibleTo;
        }

        public static ExposurePolicy Hidden { get; } = new ExposurePolicy(ImmutableArray<SecurityDomainId>.Empty);

        public ImmutableArray<SecurityDomainId> VisibleTo { get; }

        public bool IsVisibleTo(SecurityDomainId domain)
        {
            if (domain.IsDefault)
            {
                throw new ArgumentException("Domain must be non-default.", nameof(domain));
            }

            foreach (var visible in VisibleTo)
            {
                if (visible.Equals(domain))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
