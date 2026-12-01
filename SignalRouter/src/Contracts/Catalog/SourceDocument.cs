using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public sealed class SourceDocument
    {
        private readonly Dictionary<string, FieldValue> _byName;

        public SourceDocument(ValueArray<NamedField> fields)
        {
            _byName = new Dictionary<string, FieldValue>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                if (_byName.ContainsKey(field.Name))
                {
                    throw new ArgumentException(
                        "Document field names must be unique.",
                        nameof(fields)
                    );
                }

                _byName.Add(field.Name, field.Value);
            }

            Fields = fields;
        }

        public ValueArray<NamedField> Fields { get; }

        public bool TryGetValue(string name, out FieldValue value)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            return _byName.TryGetValue(name, out value);
        }
    }

    public interface ISampledSourceReader
    {
        SampledDocument? Read();
    }

    public sealed class SampledDocument
    {
        public SampledDocument(SourceDocument document, long producedAtLogicalTime)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            ProducedAtLogicalTime = producedAtLogicalTime;
        }

        public SourceDocument Document { get; }

        public long ProducedAtLogicalTime { get; }
    }
}
