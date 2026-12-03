using System;
using System.Collections.Generic;
using System.Text;

namespace UnityKits.SignalRouter
{
    public interface IStateCodec
    {
        byte[] Encode(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents);

        ContentHash Hash(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents);
    }

    public sealed class CanonicalStateCodec : IStateCodec
    {
        public static CanonicalStateCodec Instance { get; } = new CanonicalStateCodec();

        public byte[] Encode(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents)
        {
            if (documents == null)
                throw new ArgumentNullException(nameof(documents));
            var builder = new StringBuilder();
            var documentIds = new List<string>(documents.Keys);
            documentIds.Sort(StringComparer.Ordinal);
            foreach (var documentId in documentIds)
            {
                builder.Append(documentId).Append('\n');
                var fields = documents[documentId];
                var names = new List<string>(fields.Keys);
                names.Sort(StringComparer.Ordinal);
                foreach (var name in names)
                {
                    var value = fields[name];
                    if (value.Kind == StateFieldKind.Double && (double.IsNaN(value.DoubleValue) || double.IsInfinity(value.DoubleValue)))
                    {
                        throw new ArgumentException("State values cannot be NaN or Infinity.");
                    }

                    builder.Append(name).Append('=').Append(value.Kind.ToString()).Append(':').Append(value.CanonicalText()).Append('\n');
                }
            }

            return Encoding.UTF8.GetBytes(builder.ToString());
        }

        public ContentHash Hash(IReadOnlyDictionary<string, IReadOnlyDictionary<string, StateValue>> documents) => ContentHash.FromBytes(Encode(documents));
    }
}
