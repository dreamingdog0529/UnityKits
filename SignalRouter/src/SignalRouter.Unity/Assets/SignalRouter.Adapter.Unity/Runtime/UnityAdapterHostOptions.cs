using System;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Adapter.Unity
{
    public sealed class UnityAdapterHostOptions
    {
        public UnityAdapterHostOptions(
            string incarnationPrefix,
            byte[] redactionKey,
            ValueArray<PrincipalDomainBinding> principalDomains,
            SecurityDomainId recordDomain,
            ReplayComparisonProfile recordingProfile
        )
        {
            IncarnationPrefix = ContractGrammar.ValidateIdentifier(
                incarnationPrefix,
                nameof(incarnationPrefix)
            );
            RedactionKey = redactionKey ?? throw new ArgumentNullException(nameof(redactionKey));
            PrincipalDomains = principalDomains;
            if (recordDomain.IsDefault)
            {
                throw new ArgumentException(
                    "Options require a non-default record domain.",
                    nameof(recordDomain)
                );
            }

            RecordDomain = recordDomain;
            RecordingProfile = recordingProfile
                ?? throw new ArgumentNullException(nameof(recordingProfile));
        }

        public string IncarnationPrefix { get; }

        public byte[] RedactionKey { get; }

        public ValueArray<PrincipalDomainBinding> PrincipalDomains { get; }

        public SecurityDomainId RecordDomain { get; }

        public ReplayComparisonProfile RecordingProfile { get; }

        public IArtifactStore ArtifactStore { get; set; }

        public bool AllowNonDurableStore { get; set; }
    }
}
