using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityEngine;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class ManifestEntry
    {
        public ManifestEntry(string name, FieldValue value)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (value.IsDefault)
            {
                throw new ArgumentException("A manifest entry requires a non-default value.", nameof(value));
            }

            Value = value;
        }

        public string Name { get; }

        public FieldValue Value { get; }
    }

    public static class EnvironmentManifest
    {
        public const string SourceKey = "environment-manifest";

        public const string ContractId = "environment-manifest";

        public const string ContractVersion = ContractGrammar.DefaultVersion;

        private const int MaxManifestDocumentBytes = 8192;

        public static void RegisterSource(IRegistry registry, IReadOnlyList<ManifestEntry> entries)
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var fields = new List<SourceFieldSchema>(entries.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (!seen.Add(entry.Name))
                {
                    throw new ArgumentException("Manifest entry names must be unique: " + entry.Name, nameof(entries));
                }

                fields.Add(new SourceFieldSchema(entry.Name, FieldTypeOf(entry.Value), Sensitivity.Standard));
            }

            registry.RegisterStateSource(new StateSourceRegistration(SourceKey, new StateSourceContractDescriptor(ContractId, ImmutableArray.CreateRange(fields), agentVisible: false, recordVisible: true, maxDocumentBytes: MaxManifestDocumentBytes, contractVersion: ContractVersion), StateSourceClass.RevisionBound));
        }

        public static SourceDocument BuildDocument(IReadOnlyList<ManifestEntry> entries)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var fields = new List<NamedField>(entries.Count);
            foreach (var entry in entries)
            {
                fields.Add(new NamedField(entry.Name, entry.Value));
            }

            return new SourceDocument(ImmutableArray.CreateRange(fields));
        }

        public static PublicationAnswer Publish(SignalRouterKernel kernel, IReadOnlyList<ManifestEntry> entries)
        {
            if (kernel == null)
            {
                throw new ArgumentNullException(nameof(kernel));
            }

            return kernel.PublishSourceDocument(new SourcePublication(SourceKey, BuildDocument(entries), EventCausation.None));
        }

        private static FieldType FieldTypeOf(FieldValue value)
        {
            switch (value.Kind)
            {
                case FieldValueKind.Integer:
                    return FieldType.Integer;
                case FieldValueKind.Boolean:
                    return FieldType.Boolean;
                case FieldValueKind.Float:
                    return FieldType.Float;
                default:
                    return FieldType.String;
            }
        }
    }

    public sealed class ManifestMismatch
    {
        public ManifestMismatch(string name, FieldValue? recorded, FieldValue? current)
        {
            Name = name;
            Recorded = recorded;
            Current = current;
        }

        public string Name { get; }

        public FieldValue? Recorded { get; }

        public FieldValue? Current { get; }
    }

    public sealed class ManifestGateResult
    {
        private ManifestGateResult(bool passed, string code, IReadOnlyList<ManifestMismatch> mismatches)
        {
            Passed = passed;
            Code = code;
            Mismatches = mismatches;
        }

        public static readonly ManifestGateResult Pass = new ManifestGateResult(true, null, Array.Empty<ManifestMismatch>());

        public static ManifestGateResult Fail(string code, IReadOnlyList<ManifestMismatch> mismatches) => new ManifestGateResult(false, code, mismatches ?? Array.Empty<ManifestMismatch>());

        public bool Passed { get; }

        public string Code { get; }

        public IReadOnlyList<ManifestMismatch> Mismatches { get; }
    }

    public static class EnvironmentManifestGate
    {
        public const string MismatchCode = "EnvironmentManifestMismatch";

        public const string MissingCode = "EnvironmentManifestMissing";

        public const string UnreadableCode = "EnvironmentManifestUnreadable";

        public static bool IsDevelopmentAllowed()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return true;
#else
            return Application.isEditor || Debug.isDebugBuild;
#endif
        }

        public static ManifestGateResult Check(byte[] session, IReadOnlyList<ManifestEntry> current, SessionReadLimits limits = null)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (current == null)
            {
                throw new ArgumentNullException(nameof(current));
            }

            var reading = SessionReader.Read(session, limits ?? SessionReadLimits.Default);
            if (reading.IntegrityFailure)
            {
                return ManifestGateResult.Fail(UnreadableCode, null);
            }

            EvidenceCheckpoint opened = null;
            for (var i = 0; i < reading.Checkpoints.Length; i++)
            {
                if (reading.Checkpoints[i].Kind == CheckpointKind.RecordingOpened)
                {
                    opened = reading.Checkpoints[i];
                    break;
                }
            }

            if (opened == null)
            {
                return ManifestGateResult.Fail(UnreadableCode, null);
            }

            Dictionary<string, FieldValue> recorded = null;
            if (reading.TryGetBlob(opened.BaseSnapshotDigest, out var payload))
            {
                ObservationSnapshot snapshot;
                try
                {
                    snapshot = DeterministicStateCodec.Default.Decode(payload, opened.InstanceId, 0);
                }
                catch (CanonicalStateFormatException)
                {
                    return ManifestGateResult.Fail(UnreadableCode, null);
                }

                for (var i = 0; i < snapshot.Sources.Length; i++)
                {
                    var source = snapshot.Sources[i];
                    if (!string.Equals(source.Key, EnvironmentManifest.SourceKey, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!source.Omission.HasValue)
                    {
                        recorded = new Dictionary<string, FieldValue>(StringComparer.Ordinal);
                        for (var f = 0; f < source.Fields.Length; f++)
                        {
                            recorded[source.Fields[f].Name] = source.Fields[f].Value;
                        }
                    }

                    break;
                }
            }

            var currentByName = new Dictionary<string, FieldValue>(StringComparer.Ordinal);
            foreach (var entry in current)
            {
                currentByName[entry.Name] = entry.Value;
            }

            if (recorded == null)
            {
                return currentByName.Count == 0 ? ManifestGateResult.Pass : ManifestGateResult.Fail(MissingCode, null);
            }

            if (currentByName.Count == 0)
            {
                return ManifestGateResult.Fail(MissingCode, null);
            }

            var mismatches = new List<ManifestMismatch>();
            foreach (var pair in recorded)
            {
                if (!currentByName.TryGetValue(pair.Key, out var currentValue))
                {
                    mismatches.Add(new ManifestMismatch(pair.Key, pair.Value, null));
                }
                else if (!currentValue.Equals(pair.Value))
                {
                    mismatches.Add(new ManifestMismatch(pair.Key, pair.Value, currentValue));
                }
            }

            foreach (var pair in currentByName)
            {
                if (!recorded.ContainsKey(pair.Key))
                {
                    mismatches.Add(new ManifestMismatch(pair.Key, null, pair.Value));
                }
            }

            mismatches.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return mismatches.Count == 0 ? ManifestGateResult.Pass : ManifestGateResult.Fail(MismatchCode, mismatches);
        }
    }
}
