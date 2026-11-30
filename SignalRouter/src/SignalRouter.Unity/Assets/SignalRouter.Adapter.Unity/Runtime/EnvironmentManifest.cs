using System;
using System.Collections.Generic;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.CanonicalState;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity
{
    public sealed class ManifestEntry
    {
        public ManifestEntry(string name, FieldValue value)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (value.IsDefault)
            {
                throw new ArgumentException(
                    "A manifest entry requires a non-default value.",
                    nameof(value)
                );
            }

            Value = value;
        }

        public string Name { get; }

        public FieldValue Value { get; }
    }

    public static class EnvironmentManifest
    {
        public static readonly StateSourceKey SourceKey = new StateSourceKey(
            "environment-manifest"
        );

        public static readonly StateSourceContractRef Contract = new StateSourceContractRef(
            new StateSourceContractId("environment-manifest"),
            new ContractVersion(1, 0)
        );

        public static void RegisterSource(
            IBootstrapRegistry bootstrap,
            IReadOnlyList<ManifestEntry> entries
        )
        {
            if (bootstrap == null)
            {
                throw new ArgumentNullException(nameof(bootstrap));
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
                    throw new ArgumentException(
                        "Manifest entry names must be unique: " + entry.Name,
                        nameof(entries)
                    );
                }

                fields.Add(
                    new SourceFieldSchema(
                        entry.Name,
                        FieldTypeOf(entry.Value),
                        Sensitivity.Standard
                    )
                );
            }

            bootstrap.RegisterStateSource(
                new StateSourceRegistration(
                    SourceKey,
                    new StateSourceContractDescriptor(
                        Contract,
                        ValueArray<SourceFieldSchema>.From(fields),
                        agentVisible: false,
                        recordVisible: true,
                        maxDocumentBytes: 8192
                    ),
                    StateSourceClass.RevisionBound
                )
            );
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

            return new SourceDocument(ValueArray<NamedField>.From(fields));
        }

        public static PublicationAnswer Publish(
            IIngressSink sink,
            IReadOnlyList<ManifestEntry> entries
        )
        {
            if (sink == null)
            {
                throw new ArgumentNullException(nameof(sink));
            }

            return sink.PublishSourceDocument(
                new SourcePublication(SourceKey, BuildDocument(entries), EventCausation.None)
            );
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
                    // null のエントリは文字列フィールドに乗って運ばれます。スキーマは、宣言された
                    // どの型に対してもそれを許します（set-value の契約を見てください）。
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
        private ManifestGateResult(
            bool passed,
            string code,
            IReadOnlyList<ManifestMismatch> mismatches
        )
        {
            Passed = passed;
            Code = code;
            Mismatches = mismatches;
        }

        public static readonly ManifestGateResult Pass = new ManifestGateResult(
            true,
            null,
            new ManifestMismatch[0]
        );

        public static ManifestGateResult Fail(
            string code,
            IReadOnlyList<ManifestMismatch> mismatches
        ) => new ManifestGateResult(false, code, mismatches ?? new ManifestMismatch[0]);

        public bool Passed { get; }

        public string Code { get; }

        public IReadOnlyList<ManifestMismatch> Mismatches { get; }
    }

    public static class EnvironmentManifestGate
    {
        public const string MismatchCode = "EnvironmentManifestMismatch";

        public const string MissingCode = "EnvironmentManifestMissing";

        public const string UnreadableCode = "EnvironmentManifestUnreadable";

        public static ManifestGateResult Check(
            byte[] artifact,
            IReadOnlyList<ManifestEntry> current,
            ArtifactReadLimits limits
        )
        {
            if (artifact == null)
            {
                throw new ArgumentNullException(nameof(artifact));
            }

            if (current == null)
            {
                throw new ArgumentNullException(nameof(current));
            }

            if (limits == null)
            {
                throw new ArgumentNullException(nameof(limits));
            }

            var reading = ArtifactReader.Read(artifact, limits);
            if (reading.IntegrityFailure)
            {
                return ManifestGateResult.Fail(UnreadableCode, null);
            }

            RecordingOpened opened = null;
            for (var i = 0; i < reading.Cuts.Count; i++)
            {
                if (reading.Cuts[i] is RecordingOpened candidate)
                {
                    opened = candidate;
                    break;
                }
            }

            if (opened == null)
            {
                return ManifestGateResult.Fail(UnreadableCode, null);
            }

            Dictionary<string, FieldValue> recorded = null;
            if (reading.TryGetBlob(opened.BaseSnapshot, out var payload))
            {
                ObservationMaterialization materialization;
                try
                {
                    // リビジョンの側は来歴であって、比較の材料には決してなりません
                    // （ADR 0012）。このゲートが比べるのはフィールドの値です。
                    materialization = new CanonicalStateCodec().Decode(
                        payload,
                        opened.Incarnation,
                        new SourceRevision(0)
                    );
                }
                catch (CanonicalStateFormatException)
                {
                    return ManifestGateResult.Fail(UnreadableCode, null);
                }

                for (var i = 0; i < materialization.Sources.Count; i++)
                {
                    var source = materialization.Sources[i];
                    if (!source.Key.Equals(EnvironmentManifest.SourceKey))
                    {
                        continue;
                    }

                    if (!source.Omission.HasValue)
                    {
                        recorded = new Dictionary<string, FieldValue>(StringComparer.Ordinal);
                        for (var f = 0; f < source.Fields.Count; f++)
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
                return currentByName.Count == 0
                    ? ManifestGateResult.Pass
                    : ManifestGateResult.Fail(MissingCode, null);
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
            return mismatches.Count == 0
                ? ManifestGateResult.Pass
                : ManifestGateResult.Fail(MismatchCode, mismatches);
        }
    }
}
