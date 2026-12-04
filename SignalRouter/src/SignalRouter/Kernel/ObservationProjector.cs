using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal readonly struct ObservationBudget
    {
        internal ObservationBudget(int maxBytes, int maxNodes)
        {
            MaxBytes = maxBytes;
            MaxNodes = maxNodes;
        }

        internal int MaxBytes { get; }

        internal int MaxNodes { get; }
    }

    internal sealed class ProjectionResult
    {
        internal ProjectionResult(ObservationSnapshot snapshot, bool truncated, int approximateBytes)
        {
            Snapshot = snapshot;
            Truncated = truncated;
            ApproximateBytes = approximateBytes;
        }

        internal ObservationSnapshot Snapshot { get; }

        internal bool Truncated { get; }

        internal int ApproximateBytes { get; }
    }

    internal static class ObservationProjector
    {
        // 比較はキャッシュする。集約側が正規の順序を検証するので、並べ直さず正規の順序で出力でき、構築はコピーなしで済むため
        private static readonly Comparison<ObservedAttribute> _attributeOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private static readonly Comparison<ObservedCapability> _capabilityOrder = ObservedCapability.CompareCanonical;

        private static readonly Comparison<NamedField> _fieldOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private static readonly Comparison<NodeRecord> _nodeRecordOrder = static (left, right) => string.CompareOrdinal(left.Registration.AuthorKey, right.Registration.AuthorKey);

        private static readonly Comparison<StateSourceRegistration> _sourceRegistrationOrder = static (left, right) => string.CompareOrdinal(left.Key, right.Key);

        internal static ProjectionResult Project(NodeStore store, SourceSlotTable sourceTable, ViewContractDescriptor descriptor, string domain, long logicalNow, ObservationBudget budget, int maxFieldBytes, int maxCoverageEntries, ProjectionScratch scratch)
        {
            var effectiveFieldBytes = Math.Min(maxFieldBytes, descriptor.MaxFieldBytes);
            var maxNodes = Math.Min(budget.MaxNodes, descriptor.MaxNodes);
            scratch.Begin();
            try
            {
                var coverage = scratch._coverage;
                var truncated = false;
                var bytesUsed = 0;

                var candidates = scratch._candidates;
                foreach (var record in store.LiveRecords)
                {
                    if (record.Registration.AuthorKey == null)
                    {
                        continue;
                    }

                    if (!record.Registration.Exposure.IsVisibleTo(domain))
                    {
                        continue;
                    }

                    if (!IsInScope(store, record, descriptor.Scope))
                    {
                        continue;
                    }

                    candidates.Add(record);
                }

                candidates.Sort(_nodeRecordOrder);

                var included = scratch._included;
                var includedKeys = scratch._includedKeys;
                foreach (var record in candidates)
                {
                    var cost = NodeCost(record, effectiveFieldBytes);
                    if (included.Count + 1 > maxNodes || bytesUsed + cost > budget.MaxBytes)
                    {
                        truncated = true;
                        break;
                    }

                    bytesUsed += cost;
                    included.Add(record);
                    includedKeys.Add(record.Registration.AuthorKey!);
                }

                var childCounts = scratch._childCounts;
                foreach (var record in store.LiveRecords)
                {
                    if (record.Registration.Parent == null || !record.Registration.Exposure.IsVisibleTo(domain) || !IsInScope(store, record, descriptor.Scope))
                    {
                        continue;
                    }

                    if (record.Registration.AuthorKey == null && !descriptor.IncludeKeylessNodes)
                    {
                        continue;
                    }

                    var parentKey = record.Registration.Parent;
                    childCounts.TryGetValue(parentKey, out var count);
                    childCounts[parentKey] = count + 1;
                }

                var nodes = scratch._nodes;
                foreach (var record in included)
                {
                    var key = record.Registration.AuthorKey!;
                    var attributes = scratch._attributes;
                    attributes.Clear();
                    foreach (var attribute in record.Attributes.Values)
                    {
                        if (attribute.Sensitivity == Sensitivity.Sensitive)
                        {
                            attributes.Add(new ObservedAttribute(attribute.Name, default, redacted: true));
                            continue;
                        }

                        if (ValueUnits(attribute.Value) > effectiveFieldBytes)
                        {
                            coverage.Add(new CoverageEntry(new FieldPath("nodes/" + key + "/attributes/" + attribute.Name), CoverageReason.BudgetTruncated));
                            continue;
                        }

                        attributes.Add(new ObservedAttribute(attribute.Name, attribute.Value, redacted: false));
                    }

                    attributes.Sort(_attributeOrder);

                    var capabilities = scratch._capabilities;
                    capabilities.Clear();
                    foreach (var availability in record.Availability)
                    {
                        capabilities.Add(new ObservedCapability(availability.Key, availability.Value));
                    }

                    capabilities.Sort(_capabilityOrder);

                    string? parent = null;
                    if (record.Registration.Parent != null)
                    {
                        if (includedKeys.Contains(record.Registration.Parent))
                        {
                            parent = record.Registration.Parent;
                        }
                        else
                        {
                            coverage.Add(new CoverageEntry(new FieldPath("nodes/" + key + "/parent"), CoverageReason.OutOfScope));
                        }
                    }

                    childCounts.TryGetValue(key, out var childCount);
                    nodes.Add(new ObservedNode(key, record.Registration.Role, parent, ImmutableArray.CreateRange(attributes), ImmutableArray.CreateRange(capabilities), childCount));
                }

                var sourceCandidates = scratch._sourceCandidates;
                foreach (var registration in sourceTable.Registrations)
                {
                    var visible = descriptor.Family == ViewFamily.Record ? registration.Descriptor.RecordVisible : registration.Descriptor.AgentVisible;
                    if (visible)
                    {
                        sourceCandidates.Add(registration);
                    }
                }

                sourceCandidates.Sort(_sourceRegistrationOrder);

                var sources = scratch._sources;
                foreach (var registration in sourceCandidates)
                {
                    var observed = ProjectSource(sourceTable, registration, logicalNow, effectiveFieldBytes, coverage, scratch, out var cost);
                    if (bytesUsed + cost > budget.MaxBytes)
                    {
                        truncated = true;
                        break;
                    }

                    bytesUsed += cost;
                    if (observed.Omission.HasValue)
                    {
                        coverage.Add(new CoverageEntry(new FieldPath("sources/" + registration.Key), observed.Omission.Value));
                    }

                    sources.Add(observed);
                }

                var basis = new ObservationBasis(store.InstanceId, store.Revision, descriptor.ViewId, domain, descriptor.Scope, descriptor.Version);
                var snapshot = new ObservationSnapshot(basis, ImmutableArray.CreateRange(nodes), ImmutableArray.CreateRange(sources), CoverageMap.From(coverage, maxCoverageEntries, rootTruncated: truncated));
                return new ProjectionResult(snapshot, truncated, bytesUsed);
            }
            finally
            {
                scratch.End();
            }
        }

        private static ObservedSource ProjectSource(SourceSlotTable sourceTable, StateSourceRegistration registration, long logicalNow, int maxFieldUnits, List<CoverageEntry> coverage, ProjectionScratch scratch, out int approximateBytes)
        {
            var descriptor = registration.Descriptor;
            var redactedNames = scratch._redactedNames;
            redactedNames.Clear();
            foreach (var schema in descriptor.Fields)
            {
                if (schema.Sensitivity == Sensitivity.Sensitive)
                {
                    redactedNames.Add(schema.Name);
                }
            }

            CoverageReason? omission = null;
            SourceDocument? document = null;
            if (registration.SourceClass == StateSourceClass.RevisionBound)
            {
                if (!sourceTable.TryGetDocument(registration.Key, out var adopted))
                {
                    omission = CoverageReason.SourceUnavailable;
                }
                else
                {
                    document = adopted;
                }
            }
            else
            {
                var reading = registration.SampledReader!.Read();
                if (reading == null)
                {
                    omission = CoverageReason.SourceUnavailable;
                }
                else if (logicalNow - reading.ProducedAtLogicalTime > registration.FreshnessBoundLogicalTime!.Value)
                {
                    omission = CoverageReason.Stale;
                }
                else if (!ConformsToContract(descriptor, reading.Document))
                {
                    omission = CoverageReason.SourceUnavailable;
                }
                else
                {
                    document = reading.Document;
                }
            }

            approximateBytes = 32;
            var fields = scratch._fields;
            fields.Clear();
            if (document != null)
            {
                foreach (var field in document.Fields)
                {
                    var sensitive = false;
                    foreach (var schema in descriptor.Fields)
                    {
                        if (string.Equals(schema.Name, field.Name, StringComparison.Ordinal))
                        {
                            sensitive = schema.Sensitivity == Sensitivity.Sensitive;
                            break;
                        }
                    }

                    if (sensitive)
                    {
                        continue;
                    }

                    if (ValueUnits(field.Value) > maxFieldUnits)
                    {
                        coverage.Add(new CoverageEntry(new FieldPath("sources/" + registration.Key + "/" + field.Name), CoverageReason.BudgetTruncated));
                        continue;
                    }

                    fields.Add(field);
                    approximateBytes += 2 * field.Name.Length + ValueUnits(field.Value) * 2 + 16;
                }
            }

            fields.Sort(_fieldOrder);
            redactedNames.Sort(StringComparer.Ordinal);
            return new ObservedSource(registration.Key, descriptor.ContractId, ImmutableArray.CreateRange(fields), ImmutableArray.CreateRange(redactedNames), omission, descriptor.ContractVersion);
        }

        private static bool ConformsToContract(StateSourceContractDescriptor descriptor, SourceDocument document)
        {
            var totalBytes = 32;
            foreach (var field in document.Fields)
            {
                SourceFieldSchema? declared = null;
                foreach (var schema in descriptor.Fields)
                {
                    if (string.Equals(schema.Name, field.Name, StringComparison.Ordinal))
                    {
                        declared = schema;
                        break;
                    }
                }

                if (declared == null)
                {
                    return false;
                }

                if (field.Value.Kind != FieldValueKind.Null && !TypeMatches(declared.Value.Type, field.Value.Kind))
                {
                    return false;
                }

                totalBytes += 2 * field.Name.Length + ValueUnits(field.Value) * 2 + 16;
            }

            return totalBytes <= descriptor.MaxDocumentBytes;
        }

        private static bool TypeMatches(FieldType declared, FieldValueKind actual)
        {
            switch (declared)
            {
                case FieldType.String:
                    return actual == FieldValueKind.String;
                case FieldType.Integer:
                    return actual == FieldValueKind.Integer;
                case FieldType.Boolean:
                    return actual == FieldValueKind.Boolean;
                case FieldType.Float:
                    return actual == FieldValueKind.Float;
                default:
                    return false;
            }
        }

        internal static bool IsInScope(NodeStore store, NodeRecord record, string scope)
        {
            if (string.Equals(scope, ViewContractDescriptor.RootScope, StringComparison.Ordinal))
            {
                return true;
            }

            var current = record;
            while (true)
            {
                if (current.Registration.AuthorKey != null && string.Equals(current.Registration.AuthorKey, scope, StringComparison.Ordinal))
                {
                    return true;
                }

                if (current.Registration.Parent == null || !store.TryResolveByKey(current.Registration.Parent, out current!))
                {
                    return false;
                }
            }
        }

        private static int NodeCost(NodeRecord record, int maxFieldBytes)
        {
            var cost = 64 + 2 * record.Registration.AuthorKey!.Length;
            foreach (var attribute in record.Attributes.Values)
            {
                var units = attribute.Sensitivity == Sensitivity.Sensitive ? 0 : Math.Min(ValueUnits(attribute.Value), maxFieldBytes);
                cost += 2 * attribute.Name.Length + units * 2 + 16;
            }

            cost += 24 * record.Availability.Count;
            return cost;
        }

        private static int ValueUnits(FieldValue value)
        {
            return value.Kind == FieldValueKind.String ? value.AsString.Length : 4;
        }
    }
}
