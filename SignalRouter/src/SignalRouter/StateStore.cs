using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    public sealed class StateDocumentWriter
    {
        private readonly Dictionary<string, StateValue> _fields = new Dictionary<string, StateValue>(StringComparer.Ordinal);
        private readonly StateDocumentSchema _schema;

        internal StateDocumentWriter(StateDocumentSchema schema)
        {
            _schema = schema;
        }

        public StateDocumentWriter Set(string name, StateValue value)
        {
            var field = _schema.FindField(name);
            if (field == null)
                throw new ArgumentException("Unknown field '" + name + "' for document '" + _schema.DocumentId + "'.", nameof(name));
            if (value.Kind != field.Kind)
                throw new ArgumentException("Field '" + name + "' must be " + field.Kind + " but was " + value.Kind + ".", nameof(value));
            _fields[name] = value;
            return this;
        }

        internal IReadOnlyDictionary<string, StateValue> Fields => _fields;
    }

    public sealed class StateSnapshot
    {
        internal StateSnapshot(long revision, IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents, ContentHash hash)
        {
            Revision = revision;
            Documents = documents;
            Hash = hash;
        }

        public long Revision { get; }

        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> Documents { get; }

        public ContentHash Hash { get; }

        public IReadOnlyDictionary<string, StateValue>? GetDocument(string documentId) => Documents.TryGetValue(documentId ?? string.Empty, out var fields) ? fields : null;
    }

    public sealed class StateStore
    {
        private readonly Dictionary<string, StateDocumentSchema> _schemas = new Dictionary<string, StateDocumentSchema>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyDictionary<string, StateValue>> _documents = new Dictionary<string, IReadOnlyDictionary<string, StateValue>>(StringComparer.Ordinal);
        private readonly SignalKernel _kernel;
        private readonly IStateCodec _codec;

        internal StateStore(SignalKernel kernel, IStateCodec codec, IEnumerable<StateDocumentSchema> schemas)
        {
            _kernel = kernel;
            _codec = codec;
            if (schemas != null)
            {
                foreach (var schema in schemas)
                {
                    if (_schemas.ContainsKey(schema.DocumentId))
                        throw new ArgumentException("Duplicate state document '" + schema.DocumentId + "'.");
                    _schemas[schema.DocumentId] = schema;
                }
            }
        }

        public long Revision { get; private set; }

        public IReadOnlyList<StateDocumentSchema> Schemas
        {
            get
            {
                var list = new List<StateDocumentSchema>(_schemas.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.DocumentId, b.DocumentId));
                return list;
            }
        }

        public void Publish(string documentId, Action<StateDocumentWriter> write)
        {
            if (write == null)
                throw new ArgumentNullException(nameof(write));
            var schema = RequireSchema(documentId);
            var writer = new StateDocumentWriter(schema);
            write(writer);
            Publish(documentId, writer.Fields);
        }

        public void Publish(string documentId, IReadOnlyDictionary<string, StateValue> fields)
        {
            var schema = RequireSchema(documentId);
            if (fields == null)
                throw new ArgumentNullException(nameof(fields));
            var copy = new Dictionary<string, StateValue>(StringComparer.Ordinal);
            foreach (var pair in fields)
            {
                var field = schema.FindField(pair.Key);
                if (field == null)
                    throw new ArgumentException("Unknown field '" + pair.Key + "' for document '" + documentId + "'.", nameof(fields));
                if (pair.Value.Kind != field.Kind)
                    throw new ArgumentException("Field '" + pair.Key + "' must be " + field.Kind + " but was " + pair.Value.Kind + ".", nameof(fields));
                copy[pair.Key] = pair.Value;
            }

            foreach (var field in schema.Fields)
            {
                if (field.Required && !copy.ContainsKey(field.Name))
                {
                    throw new ArgumentException("Missing required field '" + field.Name + "' for document '" + documentId + "'.", nameof(fields));
                }
            }

            if (_documents.TryGetValue(documentId, out var existing) && SameDocument(existing, copy))
                return;
            _documents[documentId] = copy;
            Revision++;
            _kernel.NotifyStatePublished(documentId, copy, GetSnapshot().Hash);
        }

        public StateSnapshot GetSnapshot()
        {
            var copy = new Dictionary<string, IReadOnlyDictionary<string, StateValue>>(StringComparer.Ordinal);
            foreach (var pair in _documents)
                copy[pair.Key] = Guard.CopyValues(pair.Value);
            return new StateSnapshot(Revision, copy, _codec.Hash(copy));
        }

        public IReadOnlyDictionary<string, StateValue>? GetDocument(string documentId) => _documents.TryGetValue(documentId ?? string.Empty, out var fields) ? Guard.CopyValues(fields) : null;

        public bool Evaluate(StatePredicate predicate)
        {
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));
            return predicate.Evaluate(GetSnapshot().Documents);
        }

        private StateDocumentSchema RequireSchema(string documentId)
        {
            Guard.Name(documentId, nameof(documentId));
            if (_schemas.TryGetValue(documentId, out var schema))
                return schema;
            throw new KeyNotFoundException("Unknown state document '" + documentId + "'.");
        }

        private static bool SameDocument(IReadOnlyDictionary<string, StateValue> left, Dictionary<string, StateValue> right)
        {
            if (left.Count != right.Count)
                return false;
            foreach (var pair in left)
            {
                if (!right.TryGetValue(pair.Key, out var value) || !pair.Value.Equals(value))
                    return false;
            }

            return true;
        }
    }
}
