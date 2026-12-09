using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    internal sealed class CamelCaseEnumJsonConverter : JsonStringEnumConverter
    {
        public CamelCaseEnumJsonConverter()
            : base(JsonNamingPolicy.CamelCase) { }
    }
}
