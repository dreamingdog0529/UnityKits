using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter
{
    public sealed class ExposurePolicy
    {
        public ExposurePolicy(ImmutableArray<string> visibleTo)
        {
            foreach (var domain in visibleTo)
            {
                ContractGrammar.ValidateIdentifier(domain, nameof(visibleTo));
            }

            VisibleTo = visibleTo;
        }

        public ExposurePolicy(IEnumerable<string> visibleTo)
            : this(ImmutableArray.CreateRange(visibleTo ?? throw new ArgumentNullException(nameof(visibleTo)))) { }

        public static ExposurePolicy Hidden { get; } = new ExposurePolicy(ImmutableArray<string>.Empty);

        public static ExposurePolicy Default { get; } = new ExposurePolicy(ImmutableArray.Create(SecurityOptions.DefaultDomainName, SecurityOptions.DefaultRecordDomainName));

        public ImmutableArray<string> VisibleTo { get; }

        public bool IsVisibleTo(string domain)
        {
            ContractGrammar.ValidateIdentifier(domain, nameof(domain));

            foreach (var visible in VisibleTo)
            {
                if (string.Equals(visible, domain, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
