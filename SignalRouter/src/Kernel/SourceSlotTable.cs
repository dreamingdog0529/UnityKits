using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class SourceSlotTable
    {
        private readonly Dictionary<StateSourceKey, StateSourceRegistration> _registrations =
            new Dictionary<StateSourceKey, StateSourceRegistration>();

        private readonly Dictionary<StateSourceKey, SourceDocument> _documents =
            new Dictionary<StateSourceKey, SourceDocument>();

        internal void Register(StateSourceRegistration registration)
        {
            if (registration == null)
            {
                throw new ArgumentNullException(nameof(registration));
            }

            if (_registrations.ContainsKey(registration.Key))
            {
                throw new ArgumentException(
                    "Duplicate state-source key; uniqueness is enforced at registration (semantic-model.md 8).",
                    nameof(registration)
                );
            }

            _registrations.Add(registration.Key, registration);
        }

        internal bool TryGetRegistration(
            StateSourceKey key,
            out StateSourceRegistration registration
        )
        {
            return _registrations.TryGetValue(key, out registration!);
        }

        internal ValueArray<StateSourceBinding> SnapshotBindings()
        {
            var bindings = new StateSourceBinding[_registrations.Count];
            var index = 0;
            foreach (var registration in _registrations.Values)
            {
                bindings[index++] = new StateSourceBinding(
                    registration.Key,
                    registration.Descriptor.Contract
                );
            }

            Array.Sort(bindings, static (left, right) =>
                string.CompareOrdinal(left.Key.Value, right.Key.Value)
            );
            return ValueArray<StateSourceBinding>.From(bindings);
        }

        internal bool TryAdopt(
            StateSourceKey key,
            SourceDocument document,
            int approximateBytes,
            NodeStore store
        )
        {
            if (
                !_registrations.TryGetValue(key, out var registration)
                || registration.SourceClass != StateSourceClass.RevisionBound
            )
            {
                return false;
            }

            var descriptor = registration.Descriptor;
            if (approximateBytes > descriptor.MaxDocumentBytes)
            {
                return false;
            }

            var retained = new List<NamedField>();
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
                    return false; // 宣言されていないフィールドです
                }

                if (
                    field.Value.Kind != FieldValueKind.Null
                    && !Matches(declared.Value.Type, field.Value.Kind)
                )
                {
                    return false; // 実行時の型がスキーマと食い違っています
                }

                if (declared.Value.Sensitivity != Sensitivity.Sensitive)
                {
                    retained.Add(field);
                }
            }

            _documents[key] = new SourceDocument(ValueArray<NamedField>.From(retained));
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

        internal bool TryGetDocument(StateSourceKey key, out SourceDocument document)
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

                var visible =
                    family == ViewFamily.Record
                        ? registration.Descriptor.RecordVisible
                        : registration.Descriptor.AgentVisible;
                if (visible)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
