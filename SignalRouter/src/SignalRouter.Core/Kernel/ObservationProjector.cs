using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Kernel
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
        internal ProjectionResult(ObservationMaterialization materialization, bool truncated, int approximateBytes)
        {
            Materialization = materialization;
            Truncated = truncated;
            ApproximateBytes = approximateBytes;
        }

        internal ObservationMaterialization Materialization { get; }

        internal bool Truncated { get; }

        internal int ApproximateBytes { get; }
    }

    internal static class ObservationProjector
    {
        // 比較はキャッシュする。集約側が正規の順序を検証するので、並べ直さず正規の順序で出力でき、構築はコピーなしで済むため
        private static readonly Comparison<MaterializedAttribute> _attributeOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private static readonly Comparison<MaterializedCapability> _capabilityOrder = MaterializedCapability.CompareCanonical;

        private static readonly Comparison<NamedField> _fieldOrder = static (left, right) => string.CompareOrdinal(left.Name, right.Name);

        internal static ProjectionResult Materialize(NodeStore store, SourceSlotTable sourceTable, ViewContractDescriptor descriptor, SecurityDomainId domain, long logicalNow, ObservationBudget budget, int maxFieldBytes, int maxCompletenessEntries, ProjectionScratch scratch)
        {
            var effectiveFieldBytes = Math.Min(maxFieldBytes, descriptor.MaxFieldBytes);
            var maxNodes = Math.Min(budget.MaxNodes, descriptor.MaxNodes);
            scratch.Begin();
            try
            {
                var completeness = scratch._completeness;
                var truncated = false;
                var bytesUsed = 0;

                var candidates = scratch._candidates;
                foreach (var record in store.LiveRecords)
                {
                    if (!record.Registration.AuthorKey.HasValue)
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

                candidates.Sort((left, right) => string.CompareOrdinal(left.Registration.AuthorKey!.Value.Value, right.Registration.AuthorKey!.Value.Value));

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
                    includedKeys.Add(record.Registration.AuthorKey!.Value.Value);
                }

                var childCounts = scratch._childCounts;
                foreach (var record in store.LiveRecords)
                {
                    if (!record.Registration.Parent.HasValue || !record.Registration.Exposure.IsVisibleTo(domain) || !IsInScope(store, record, descriptor.Scope))
                    {
                        continue;
                    }

                    if (!record.Registration.AuthorKey.HasValue && !descriptor.IncludeKeylessNodes)
                    {
                        continue;
                    }

                    var parentKey = record.Registration.Parent.Value.Value;
                    childCounts.TryGetValue(parentKey, out var count);
                    childCounts[parentKey] = count + 1;
                }

                var nodes = scratch._nodes;
                foreach (var record in included)
                {
                    var key = record.Registration.AuthorKey!.Value;
                    var attributes = scratch._attributes;
                    attributes.Clear();
                    foreach (var attribute in record.Attributes.Values)
                    {
                        if (attribute.Sensitivity == Sensitivity.Sensitive)
                        {
                            attributes.Add(new MaterializedAttribute(attribute.Name, default, redacted: true));
                            continue;
                        }

                        if (ValueUnits(attribute.Value) > effectiveFieldBytes)
                        {
                            completeness.Add(new CompletenessEntry(new FieldPath("nodes/" + key.Value + "/attributes/" + attribute.Name), CompletenessReason.BudgetTruncated));
                            continue;
                        }

                        attributes.Add(new MaterializedAttribute(attribute.Name, attribute.Value, redacted: false));
                    }

                    attributes.Sort(_attributeOrder);

                    var capabilities = scratch._capabilities;
                    capabilities.Clear();
                    foreach (var availability in record.Availability)
                    {
                        capabilities.Add(new MaterializedCapability(availability.Key, availability.Value));
                    }

                    capabilities.Sort(_capabilityOrder);

                    AuthorKey? parent = null;
                    if (record.Registration.Parent.HasValue)
                    {
                        if (includedKeys.Contains(record.Registration.Parent.Value.Value))
                        {
                            parent = record.Registration.Parent.Value;
                        }
                        else
                        {
                            completeness.Add(new CompletenessEntry(new FieldPath("nodes/" + key.Value + "/parent"), CompletenessReason.OutOfScope));
                        }
                    }

                    childCounts.TryGetValue(key.Value, out var childCount);
                    nodes.Add(new MaterializedNode(key, record.Registration.Role, parent, ImmutableArray.CreateRange(attributes), ImmutableArray.CreateRange(capabilities), childCount));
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

                sourceCandidates.Sort((left, right) => string.CompareOrdinal(left.Key.Value, right.Key.Value));

                var sources = scratch._sources;
                foreach (var registration in sourceCandidates)
                {
                    var materialized = MaterializeSource(sourceTable, registration, logicalNow, effectiveFieldBytes, completeness, scratch, out var cost);
                    if (bytesUsed + cost > budget.MaxBytes)
                    {
                        truncated = true;
                        break;
                    }

                    bytesUsed += cost;
                    if (materialized.Omission.HasValue)
                    {
                        completeness.Add(new CompletenessEntry(new FieldPath("sources/" + registration.Key.Value), materialized.Omission.Value));
                    }

                    sources.Add(materialized);
                }

                var basis = new ObservationBasis(store.Incarnation, store.Revision, descriptor.Contract, domain, descriptor.Scope);
                var materialization = new ObservationMaterialization(basis, ImmutableArray.CreateRange(nodes), ImmutableArray.CreateRange(sources), CompletenessMap.From(completeness, maxCompletenessEntries, rootTruncated: truncated));
                return new ProjectionResult(materialization, truncated, bytesUsed);
            }
            finally
            {
                scratch.End();
            }
        }

        private static MaterializedSource MaterializeSource(SourceSlotTable sourceTable, StateSourceRegistration registration, long logicalNow, int maxFieldUnits, List<CompletenessEntry> completeness, ProjectionScratch scratch, out int approximateBytes)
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

            CompletenessReason? omission = null;
            SourceDocument? document = null;
            if (registration.SourceClass == StateSourceClass.RevisionBound)
            {
                if (!sourceTable.TryGetDocument(registration.Key, out var adopted))
                {
                    omission = CompletenessReason.SourceUnavailable;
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
                    omission = CompletenessReason.SourceUnavailable;
                }
                else if (logicalNow - reading.ProducedAtLogicalTime > registration.FreshnessBoundLogicalTime!.Value)
                {
                    omission = CompletenessReason.Stale;
                }
                else if (!ConformsToContract(descriptor, reading.Document))
                {
                    omission = CompletenessReason.SourceUnavailable;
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
                        completeness.Add(new CompletenessEntry(new FieldPath("sources/" + registration.Key.Value + "/" + field.Name), CompletenessReason.BudgetTruncated));
                        continue;
                    }

                    fields.Add(field);
                    approximateBytes += 2 * field.Name.Length + ValueUnits(field.Value) * 2 + 16;
                }
            }

            fields.Sort(_fieldOrder);
            redactedNames.Sort(StringComparer.Ordinal);
            return new MaterializedSource(registration.Key, descriptor.Contract, ImmutableArray.CreateRange(fields), ImmutableArray.CreateRange(redactedNames), omission);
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
                if (current.Registration.AuthorKey.HasValue && string.Equals(current.Registration.AuthorKey.Value.Value, scope, StringComparison.Ordinal))
                {
                    return true;
                }

                if (!current.Registration.Parent.HasValue || !store.TryResolveByKey(current.Registration.Parent.Value, out current!))
                {
                    return false;
                }
            }
        }

        private static int NodeCost(NodeRecord record, int maxFieldBytes)
        {
            var cost = 64 + 2 * record.Registration.AuthorKey!.Value.Value.Length;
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
