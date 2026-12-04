using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    internal sealed class NodeRecord
    {
        internal NodeRecord(NodeId id, NodeRegistration registration)
        {
            Id = id;
            Registration = registration;
            Attributes = new Dictionary<string, NodeAttribute>(StringComparer.Ordinal);
            foreach (var attribute in registration.Attributes)
            {
                Attributes[attribute.Name] = attribute;
            }

            Availability = new Dictionary<CapabilityId, bool>();
            foreach (var capability in registration.Capabilities)
            {
                Availability[capability.Capability] = capability.InitiallyAvailable;
            }
        }

        internal NodeId Id { get; }

        internal NodeRegistration Registration { get; }

        internal Dictionary<string, NodeAttribute> Attributes { get; }

        internal Dictionary<CapabilityId, bool> Availability { get; }

        internal bool Unregistered { get; set; }
    }

    internal sealed class NodeStore
    {
        private readonly Dictionary<NodeId, NodeRecord> _byId = new Dictionary<NodeId, NodeRecord>();
        private readonly Dictionary<string, NodeRecord> _byAuthorKey = new Dictionary<string, NodeRecord>(StringComparer.Ordinal);
        private long _nextNodeValue = 1;
        private long _revision;

        internal NodeStore(string instanceId)
        {
            InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));
        }

        internal string InstanceId { get; }

        internal long Revision => _revision;

        internal void AdvanceRevision()
        {
            _revision++;
        }

        internal NodeId Register(NodeRegistration registration)
        {
            if (registration == null)
            {
                throw new ArgumentNullException(nameof(registration));
            }

            if (registration.AuthorKey != null && _byAuthorKey.ContainsKey(registration.AuthorKey))
            {
                throw new ArgumentException("Duplicate author key; uniqueness is enforced at registration.", nameof(registration));
            }

            if (registration.Parent != null && !_byAuthorKey.ContainsKey(registration.Parent))
            {
                throw new ArgumentException("Dangling parent reference; a parent must be registered first.", nameof(registration));
            }

            NodeId id;
            if (registration.ExplicitNodeId.HasValue)
            {
                id = registration.ExplicitNodeId.Value;
                if (_byId.ContainsKey(id))
                {
                    throw new ArgumentException("Duplicate NodeId; uniqueness is enforced at registration.", nameof(registration));
                }
            }
            else if (registration.AuthorKey != null && !_byId.ContainsKey(new NodeId(registration.AuthorKey)))
            {
                id = new NodeId(registration.AuthorKey);
            }
            else
            {
                do
                {
                    id = new NodeId("node-" + (_nextNodeValue++).ToString(CultureInfo.InvariantCulture));
                } while (_byId.ContainsKey(id));
            }

            var record = new NodeRecord(id, registration);
            _byId.Add(id, record);
            if (registration.AuthorKey != null)
            {
                _byAuthorKey.Add(registration.AuthorKey, record);
            }

            AdvanceRevision();
            return id;
        }

        internal bool TryUnregister(NodeId node)
        {
            if (!TryResolveLive(node, out var record))
            {
                return false;
            }

            record.Unregistered = true;
            _byId.Remove(node);
            if (record.Registration.AuthorKey != null)
            {
                _byAuthorKey.Remove(record.Registration.AuthorKey);
            }

            AdvanceRevision();
            return true;
        }

        internal bool TryUpdateAttributes(NodeId node, ImmutableArray<NodeAttribute> updates)
        {
            if (updates.IsDefault)
            {
                throw new ArgumentNullException(nameof(updates));
            }

            if (!TryResolveLive(node, out var record))
            {
                return false;
            }

            foreach (var update in updates)
            {
                if (record.Attributes.TryGetValue(update.Name, out var existing) && existing.Sensitivity == Sensitivity.Sensitive && update.Sensitivity == Sensitivity.Standard)
                {
                    return false;
                }
            }

            foreach (var update in updates)
            {
                record.Attributes[update.Name] = update;
            }

            AdvanceRevision();
            return true;
        }

        internal bool TrySetAvailability(NodeId node, CapabilityId capability, bool available)
        {
            if (!TryResolveLive(node, out var record))
            {
                return false;
            }

            if (!record.Availability.TryGetValue(capability, out var current))
            {
                return false;
            }

            if (current == available)
            {
                return true;
            }

            record.Availability[capability] = available;
            AdvanceRevision();
            return true;
        }

        internal bool TryResolveLive(NodeId node, out NodeRecord record)
        {
            if (!node.IsDefault && _byId.TryGetValue(node, out record!))
            {
                return true;
            }

            record = null!;
            return false;
        }

        internal bool TryResolveByKey(string key, out NodeRecord record)
        {
            return _byAuthorKey.TryGetValue(key, out record!);
        }

        internal IEnumerable<NodeRecord> LiveRecords => _byId.Values;
    }
}
