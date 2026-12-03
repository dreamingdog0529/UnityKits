using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Kernel
{
    public sealed class KernelFaultException : Exception
    {
        public KernelFaultException(string message)
            : base(message) { }
    }

    public readonly struct PrincipalDomainBinding : IEquatable<PrincipalDomainBinding>
    {
        public PrincipalDomainBinding(string principalKind, SecurityDomainId domain)
        {
            PrincipalKind = ContractGrammar.ValidateCode(principalKind, nameof(principalKind));
            if (domain.IsDefault)
            {
                throw new ArgumentException("Binding requires a non-default domain.", nameof(domain));
            }

            Domain = domain;
        }

        public string PrincipalKind { get; }

        public SecurityDomainId Domain { get; }

        public bool Equals(PrincipalDomainBinding other) => string.Equals(PrincipalKind, other.PrincipalKind, StringComparison.Ordinal) && Domain.Equals(other.Domain);

        public override bool Equals(object? obj) => obj is PrincipalDomainBinding other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(PrincipalKind), Domain.GetHashCode());

        public static bool operator ==(PrincipalDomainBinding left, PrincipalDomainBinding right) => left.Equals(right);

        public static bool operator !=(PrincipalDomainBinding left, PrincipalDomainBinding right) => !left.Equals(right);
    }

    public sealed class KernelOptions
    {
        private readonly Dictionary<string, SecurityDomainId> _domainsByKind;

        public KernelOptions(IMonotonicClock monotonicClock, byte[] redactionKey, ImmutableArray<PrincipalDomainBinding> principalDomains, SecurityDomainId recordDomain, IDeterministicStateCodec? deterministicStateCodec = null)
            : this(monotonicClock, redactionKey, principalDomains, recordDomain, deterministicStateCodec, KernelLimits.Default) { }

        internal KernelOptions(IMonotonicClock monotonicClock, byte[] redactionKey, ImmutableArray<PrincipalDomainBinding> principalDomains, SecurityDomainId recordDomain, IDeterministicStateCodec? deterministicStateCodec, KernelLimits limits)
        {
            MonotonicClock = monotonicClock ?? throw new ArgumentNullException(nameof(monotonicClock));
            if (redactionKey == null || redactionKey.Length == 0)
            {
                throw new ArgumentException("A non-empty redaction key is required.", nameof(redactionKey));
            }

            if (principalDomains == null)
            {
                throw new ArgumentNullException(nameof(principalDomains));
            }

            if (recordDomain.IsDefault)
            {
                throw new ArgumentException("A record domain is required.", nameof(recordDomain));
            }

            var copy = new byte[redactionKey.Length];
            Array.Copy(redactionKey, copy, redactionKey.Length);
            RedactionKey = copy;

            _domainsByKind = new Dictionary<string, SecurityDomainId>(StringComparer.Ordinal);
            foreach (var binding in principalDomains)
            {
                if (_domainsByKind.ContainsKey(binding.PrincipalKind))
                {
                    throw new ArgumentException("Principal kinds must be bound at most once.", nameof(principalDomains));
                }

                _domainsByKind.Add(binding.PrincipalKind, binding.Domain);
            }

            RecordDomain = recordDomain;
            Limits = limits ?? throw new ArgumentNullException(nameof(limits));
            DeterministicStateCodec = deterministicStateCodec;
        }

        public IMonotonicClock MonotonicClock { get; }

        internal byte[] RedactionKey { get; }

        public SecurityDomainId RecordDomain { get; }

        internal KernelLimits Limits { get; }

        public IDeterministicStateCodec? DeterministicStateCodec { get; }

        public bool TryResolveDomain(Principal principal, out SecurityDomainId domain)
        {
            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            return _domainsByKind.TryGetValue(principal.Kind, out domain);
        }
    }
}
