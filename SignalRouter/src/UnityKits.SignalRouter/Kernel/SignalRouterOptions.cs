using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter
{
    public sealed class KernelFaultException : Exception
    {
        public KernelFaultException(string message)
            : base(message) { }
    }

    public readonly struct PrincipalDomainBinding : IEquatable<PrincipalDomainBinding>
    {
        public PrincipalDomainBinding(string principalKind, string domain)
        {
            PrincipalKind = ContractGrammar.ValidateCode(principalKind, nameof(principalKind));
            Domain = ContractGrammar.ValidateIdentifier(domain, nameof(domain));
        }

        public string PrincipalKind { get; }

        public string Domain { get; }

        public bool Equals(PrincipalDomainBinding other) => string.Equals(PrincipalKind, other.PrincipalKind, StringComparison.Ordinal) && string.Equals(Domain, other.Domain, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is PrincipalDomainBinding other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(PrincipalKind), StringComparer.Ordinal.GetHashCode(Domain));

        public static bool operator ==(PrincipalDomainBinding left, PrincipalDomainBinding right) => left.Equals(right);

        public static bool operator !=(PrincipalDomainBinding left, PrincipalDomainBinding right) => !left.Equals(right);
    }

    public sealed record SecurityOptions
    {
        public const string DefaultDomainName = "default";
        public const string DefaultRecordDomainName = "record";

        private readonly Dictionary<string, string> _domainsByKind;

        public SecurityOptions(string defaultRecordDomain = DefaultRecordDomainName, IReadOnlyDictionary<string, string>? principalDomains = null, string defaultPrincipalDomain = DefaultDomainName)
        {
            DefaultRecordDomain = ContractGrammar.ValidateIdentifier(defaultRecordDomain, nameof(defaultRecordDomain));
            DefaultPrincipalDomain = ContractGrammar.ValidateIdentifier(defaultPrincipalDomain, nameof(defaultPrincipalDomain));

            _domainsByKind = new Dictionary<string, string>(StringComparer.Ordinal);
            if (principalDomains != null)
            {
                foreach (var pair in principalDomains)
                {
                    var kind = ContractGrammar.ValidateCode(pair.Key, nameof(principalDomains));
                    var domain = ContractGrammar.ValidateIdentifier(pair.Value, nameof(principalDomains));
                    _domainsByKind[kind] = domain;
                }
            }
            else
            {
                _domainsByKind[Principal.WellKnownKinds.AgentSession] = DefaultPrincipalDomain;
                _domainsByKind[Principal.WellKnownKinds.LocalUser] = DefaultPrincipalDomain;
                _domainsByKind[Principal.WellKnownKinds.TestHarness] = DefaultPrincipalDomain;
            }

            PrincipalDomains = _domainsByKind;
        }

        public string DefaultRecordDomain { get; }

        public string DefaultPrincipalDomain { get; }

        public IReadOnlyDictionary<string, string> PrincipalDomains { get; }

        public bool TryResolveDomain(Principal principal, out string domain)
        {
            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            return _domainsByKind.TryGetValue(principal.Kind, out domain!);
        }
    }

    public sealed class RedactionOptions
    {
        public const string DefaultPolicyId = "default";

        private readonly byte[] _secretKey;

        public RedactionOptions(byte[] secretKey, string policyId = DefaultPolicyId)
        {
            if (secretKey == null || secretKey.Length == 0)
            {
                throw new ArgumentException("A non-empty redaction key is required.", nameof(secretKey));
            }

            PolicyId = ContractGrammar.ValidateIdentifier(policyId, nameof(policyId));
            _secretKey = new byte[secretKey.Length];
            Array.Copy(secretKey, _secretKey, secretKey.Length);
        }

        public string PolicyId { get; }

        internal byte[] SecretKey => _secretKey;

        public byte[] CopySecretKey()
        {
            var copy = new byte[_secretKey.Length];
            Array.Copy(_secretKey, copy, _secretKey.Length);
            return copy;
        }
    }

    public sealed class SignalRouterOptions
    {
        public const string DefaultInstanceId = "default";

        private static readonly byte[] _defaultRedactionKey = new byte[] { 0x53, 0x52, 0x2D, 0x44, 0x45, 0x46, 0x41, 0x55, 0x4C, 0x54, 0x2D, 0x4B, 0x45, 0x59, 0x2D, 0x31 };

        public IMonotonicClock Clock { get; set; } = new ManualClock();

        public string InstanceId { get; set; } = DefaultInstanceId;

        public IDeterministicStateCodec? StateCodec { get; set; } = DeterministicStateCodec.Default;

        public ISessionRecorder Recorder { get; set; } = NullSessionRecorder.Instance;

        public SecurityOptions? Security { get; set; }

        public RedactionOptions? Redaction { get; set; }

        public ILogger? Logger { get; set; }

        internal KernelLimits Limits { get; set; } = KernelLimits.Default;

        internal ResolvedKernelConfiguration Resolve()
        {
            var clock = Clock ?? throw new ArgumentException("A monotonic clock is required.", nameof(Clock));
            var instanceId = ContractGrammar.ValidateIdentifier(InstanceId, nameof(InstanceId));
            var security = Security ?? new SecurityOptions();
            var redactionKey = Redaction?.SecretKey ?? _defaultRedactionKey;
            var recorder = Recorder ?? NullSessionRecorder.Instance;
            var limits = Limits ?? KernelLimits.Default;
            return new ResolvedKernelConfiguration(clock, instanceId, security, redactionKey, StateCodec, recorder, Logger, limits);
        }
    }

    internal sealed class ResolvedKernelConfiguration
    {
        internal ResolvedKernelConfiguration(IMonotonicClock clock, string instanceId, SecurityOptions security, byte[] redactionKey, IDeterministicStateCodec? stateCodec, ISessionRecorder recorder, ILogger? logger, KernelLimits limits)
        {
            MonotonicClock = clock;
            InstanceId = instanceId;
            Security = security;
            RedactionKey = redactionKey;
            DeterministicStateCodec = stateCodec;
            Recorder = recorder;
            Logger = logger;
            Limits = limits;
        }

        internal IMonotonicClock MonotonicClock { get; }

        internal string InstanceId { get; }

        internal SecurityOptions Security { get; }

        internal string RecordDomain => Security.DefaultRecordDomain;

        internal string DefaultPrincipalDomain => Security.DefaultPrincipalDomain;

        internal byte[] RedactionKey { get; }

        internal IDeterministicStateCodec? DeterministicStateCodec { get; }

        internal ISessionRecorder Recorder { get; }

        internal ILogger? Logger { get; }

        internal KernelLimits Limits { get; }

        internal bool TryResolveDomain(Principal principal, out string domain) => Security.TryResolveDomain(principal, out domain);
    }
}
