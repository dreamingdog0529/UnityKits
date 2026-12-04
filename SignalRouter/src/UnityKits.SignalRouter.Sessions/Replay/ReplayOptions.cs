using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public enum SessionProvenance
    {
        Trusted = 0,
        Untrusted = 1,
    }

    public enum ReplayMode
    {
        StrictSemantic = 0,
        ExactSession = 1,
    }

    public sealed class PredicateAllowlistEntry
    {
        public PredicateAllowlistEntry(RecordedPredicateDescriptor predicate, PredicateDefinition definition)
        {
            if (predicate.IsDefault)
            {
                throw new ArgumentException("A non-default predicate descriptor is required.", nameof(predicate));
            }

            Predicate = predicate;
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public RecordedPredicateDescriptor Predicate { get; }

        public PredicateDefinition Definition { get; }
    }

    public sealed class ReplayOptions
    {
        private static readonly byte[] _defaultRedactionKey = new byte[] { 0x53, 0x52, 0x2D, 0x44, 0x45, 0x46, 0x41, 0x55, 0x4C, 0x54, 0x2D, 0x4B, 0x45, 0x59, 0x2D, 0x31 };

        public ReplayComparisonProfile? ComparisonProfile { get; set; }

        public IReadOnlyCollection<CapabilityId>? AllowedCapabilities { get; set; }

        public IReadOnlyList<CompletionBinding>? AllowedCompletionBindings { get; set; }

        public IReadOnlyList<StateSourceBinding>? AllowedStateSources { get; set; }

        public IReadOnlyList<PredicateAllowlistEntry>? AllowedPredicates { get; set; }

        public ISecretReferenceResolver? SecretResolver { get; set; }

        public bool RequireIntegrityVerification { get; set; } = true;

        public bool FailOnExternalMutation { get; set; } = true;

        public ReplayMode Mode { get; set; } = ReplayMode.StrictSemantic;

        public SessionReadLimits? ReadLimits { get; set; }

        public byte[]? RedactionKey { get; set; }

        public IReadOnlyList<IValueNormalizer>? Normalizers { get; set; }

        public IReadOnlyList<IProfileMigration>? Migrations { get; set; }

        public IReadOnlyList<long>? RequiredAssertions { get; set; }

        public SessionProvenance Provenance { get; set; } = SessionProvenance.Trusted;

        public bool AcceptUntrustedSessions { get; set; }

        internal byte[] EffectiveRedactionKey => RedactionKey is { Length: > 0 } ? RedactionKey : _defaultRedactionKey;

        internal SessionReadLimits EffectiveReadLimits => ReadLimits ?? SessionReadLimits.Default;
    }
}
