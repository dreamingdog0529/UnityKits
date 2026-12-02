#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using MemoryPack;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace UnityKits.PlayerData.Unity.Editor
{
    public static class MemoryPackJsonConverter
    {
        private static readonly MemoryPackContractResolver _resolver = new MemoryPackContractResolver();

        private static readonly JsonSerializerSettings _settings = new JsonSerializerSettings
        {
            ContractResolver = _resolver,
            Formatting = Formatting.Indented,
            DateParseHandling = DateParseHandling.None,
            MissingMemberHandling = MissingMemberHandling.Error,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
        };

        public static string ToJson(byte[] bytes, Type documentType)
        {
            if (bytes is null)
                throw new ArgumentNullException(nameof(bytes));
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            object? value = MemoryPackSerializer.Deserialize(documentType, bytes);
            return JsonConvert.SerializeObject(value, documentType, _settings);
        }

        public static byte[] FromJson(string json, Type documentType)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            object? value = JsonConvert.DeserializeObject(json, documentType, _settings);
            return MemoryPackSerializer.Serialize(documentType, value);
        }

        public static string ToJson(object value, Type documentType)
        {
            if (value is null)
                throw new ArgumentNullException(nameof(value));
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            return JsonConvert.SerializeObject(value, documentType, _settings);
        }

        public static object ObjectFromJson(string json, Type documentType)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            object? value = JsonConvert.DeserializeObject(json, documentType, _settings);
            if (value is null)
                throw new JsonSerializationException($"JSON deserialized to null for document type '{documentType.Name}'.");
            return value;
        }

        public static bool CanRoundTrip(byte[] bytes, Type documentType, out string? failureReason)
        {
            try
            {
                string json = ToJson(bytes, documentType);
                byte[] roundTripped = FromJson(json, documentType);
                if (bytes.AsSpan().SequenceEqual(roundTripped))
                {
                    failureReason = null;
                    return true;
                }

                failureReason = "Re-serialized bytes differ from the stored payload; JSON cannot represent this document losslessly (e.g. the payload was written by a newer schema).";
                return false;
            }
            catch (Exception ex)
            {
                failureReason = ex.Message;
                return false;
            }
        }

        internal static JsonObjectContract ResolveObjectContract(Type documentType)
        {
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            if (_resolver.ResolveContract(documentType) is JsonObjectContract contract)
                return contract;
            throw new InvalidOperationException($"Type '{documentType.Name}' does not resolve to an object contract; per-field editing applies to document objects only.");
        }

        private sealed class MemoryPackContractResolver : DefaultContractResolver
        {
            protected override List<MemberInfo> GetSerializableMembers(Type objectType)
            {
                List<MemberInfo> members = base.GetSerializableMembers(objectType);

                const BindingFlags nonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                foreach (PropertyInfo property in objectType.GetProperties(nonPublicInstance))
                {
                    if (property.IsDefined(typeof(MemoryPackIncludeAttribute), inherit: true) && !members.Contains(property))
                        members.Add(property);
                }

                foreach (FieldInfo field in objectType.GetFields(nonPublicInstance))
                {
                    if (field.IsDefined(typeof(MemoryPackIncludeAttribute), inherit: true) && !members.Contains(field))
                        members.Add(field);
                }

                members.RemoveAll(static member => member.IsDefined(typeof(MemoryPackIgnoreAttribute), inherit: true));
                return members;
            }

            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
            {
                JsonProperty property = base.CreateProperty(member, memberSerialization);

                if (member.IsDefined(typeof(MemoryPackIncludeAttribute), inherit: true))
                {
                    switch (member)
                    {
                        case PropertyInfo propertyInfo:
                            property.Readable = propertyInfo.GetMethod is not null;
                            property.Writable = propertyInfo.SetMethod is not null;
                            break;
                        case FieldInfo:
                            property.Readable = true;
                            property.Writable = true;
                            break;
                    }
                }

                return property;
            }
        }
    }
}
