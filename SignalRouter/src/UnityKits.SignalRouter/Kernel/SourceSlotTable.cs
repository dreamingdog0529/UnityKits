using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal sealed class SourceSlotTable
    {
        private readonly Dictionary<string, StateSourceRegistration> _registrations = new Dictionary<string, StateSourceRegistration>(StringComparer.Ordinal);
        private readonly Dictionary<string, SourceDocument> _documents = new Dictionary<string, SourceDocument>(StringComparer.Ordinal);

        internal void Register(StateSourceRegistration registration)
        {
            if (registration == null)
            {
                throw new ArgumentNullException(nameof(registration));
            }

            if (_registrations.ContainsKey(registration.Key))
            {
                throw new ArgumentException("Duplicate state source key.", nameof(registration));
            }

            _registrations.Add(registration.Key, registration);
        }

        internal ImmutableArray<StateSourceBinding> SnapshotBindings()
        {
            var bindings = new StateSourceBinding[_registrations.Count];
            var index = 0;
            foreach (var registration in _registrations.Values)
            {
                bindings[index++] = new StateSourceBinding(registration.Key, registration.Descriptor.ContractId, registration.Descriptor.ContractVersion);
            }

            Array.Sort(bindings, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
            return ImmutableArray.CreateRange(bindings);
        }

        internal bool TryAdoptPublication(string key, SourceDocument document, int approximateBytes, NodeStore store)
        {
            if (!_registrations.TryGetValue(key, out var registration))
            {
                return false;
            }

            if (registration.SourceClass != StateSourceClass.RevisionBound)
            {
                return false;
            }

            if (approximateBytes > registration.Descriptor.MaxDocumentBytes)
            {
                return false;
            }

            var retained = new List<NamedField>();
            foreach (var field in document.Fields)
            {
                SourceFieldSchema? declared = null;
                foreach (var schema in registration.Descriptor.Fields)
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

                if (field.Value.Kind != FieldValueKind.Null && !Matches(declared.Value.Type, field.Value.Kind))
                {
                    return false;
                }

                if (declared.Value.Sensitivity != Sensitivity.Sensitive)
                {
                    retained.Add(field);
                }
            }

            _documents[key] = new SourceDocument(ImmutableArray.CreateRange(retained));
            store.AdvanceRevision();
            return true;
        }

        private static bool Matches(FieldType declared, FieldValueKind actual)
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

        internal bool TryGetDocument(string key, out SourceDocument document)
        {
            return _documents.TryGetValue(key, out document!);
        }

        internal IEnumerable<StateSourceRegistration> Registrations => _registrations.Values;

        internal bool HasSampledVisibleTo(ViewFamily family)
        {
            foreach (var registration in _registrations.Values)
            {
                if (registration.SourceClass != StateSourceClass.Sampled)
                {
                    continue;
                }

                var visible = family == ViewFamily.Record ? registration.Descriptor.RecordVisible : registration.Descriptor.AgentVisible;
                if (visible)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
