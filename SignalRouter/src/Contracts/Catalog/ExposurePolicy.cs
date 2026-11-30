using System;

namespace SignalRouter.Contracts
{
    public sealed class ExposurePolicy
    {
        public ExposurePolicy(ValueArray<SecurityDomainId> visibleTo)
        {
            VisibleTo = visibleTo;
        }

        public static ExposurePolicy Hidden { get; } =
            new ExposurePolicy(ValueArray<SecurityDomainId>.Empty);

        public ValueArray<SecurityDomainId> VisibleTo { get; }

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
