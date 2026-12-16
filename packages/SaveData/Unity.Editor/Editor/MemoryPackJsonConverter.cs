using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using MemoryPack;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityKits.SaveData.Schema;

namespace UnityKits.SaveData.Editor
{
    public static class MemoryPackJsonConverter
    {
        private static readonly MemoryPackContractResolver _resolver = new MemoryPackContractResolver();

        internal static readonly JsonLoadSettings StrictJsonLoadSettings = new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
        };

        private static readonly JsonSerializerSettings _settings = new JsonSerializerSettings
        {
            ContractResolver = _resolver,
            Formatting = Formatting.Indented,
            DateParseHandling = DateParseHandling.None,
            MissingMemberHandling = MissingMemberHandling.Error,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            MaxDepth = 64,
        };

        private static readonly MethodInfo _deserializeDictionaryMethod = typeof(MemoryPackJsonConverter).GetMethod(
            nameof(DeserializeDictionaryStrict),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

        private static readonly MethodInfo _convertKeyMethod = typeof(MemoryPackJsonConverter).GetMethod(
            nameof(ConvertDictionaryKeyGeneric),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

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
            object value = ObjectFromJson(json, documentType);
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

            JToken root = ParseStrictToken(json);
            if (TryGetDictionaryTypes(documentType, out Type keyType, out Type valueType))
            {
                if (root is not JObject obj)
                    throw new JsonSerializationException("The JSON must be an object with one entry per key.");

                try
                {
                    return _deserializeDictionaryMethod
                        .MakeGenericMethod(keyType, valueType)
                        .Invoke(null, new object[] { obj, documentType })!;
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }
            }

            JsonSerializer serializer = JsonSerializer.Create(_settings);
            using JTokenReader reader = new JTokenReader(root);
            object? value = serializer.Deserialize(reader, documentType);
            if (value is null)
                throw new JsonSerializationException(
                    $"JSON deserialized to null for document type '{documentType.Name}'."
                );
            return value;
        }

        internal static JToken ParseStrictToken(string json)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            using StringReader stringReader = new StringReader(json);
            using JsonTextReader reader = new JsonTextReader(stringReader)
            {
                DateParseHandling = DateParseHandling.None,
                MaxDepth = _settings.MaxDepth,
            };

            JToken token = JToken.Load(reader, StrictJsonLoadSettings);
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                {
                    throw new JsonReaderException(
                        $"Unexpected trailing JSON token '{reader.TokenType}' after root value."
                    );
                }
            }

            return token;
        }

        internal static JObject ParseStrictObject(string json)
        {
            JToken token = ParseStrictToken(json);
            if (token is JObject obj)
                return obj;
            throw new JsonSerializationException("The JSON must be an object.");
        }

        internal static bool TryCanonicalizeStrictJson(string json, out string canonical)
        {
            if (json is null)
            {
                canonical = string.Empty;
                return false;
            }

            try
            {
                JToken token = ParseStrictToken(json);
                canonical = token.ToString(Formatting.None);
                return true;
            }
            catch (JsonException)
            {
                canonical = string.Empty;
                return false;
            }
        }

        internal static bool TryConvertDictionaryKey(
            string rawKey,
            Type keyType,
            out object? typedKey,
            out string? error
        )
        {
            typedKey = null;
            error = null;
            if (rawKey is null)
            {
                error = "Collection key must not be null.";
                return false;
            }

            if (keyType == typeof(string))
            {
                typedKey = rawKey;
                return true;
            }

            try
            {
                typedKey = _convertKeyMethod.MakeGenericMethod(keyType).Invoke(null, new object[] { rawKey });
                return typedKey is not null;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                error = ex.InnerException.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool TryGetDictionaryTypes(Type documentType, out Type keyType, out Type valueType)
        {
            if (documentType.IsGenericType)
            {
                Type definition = documentType.GetGenericTypeDefinition();
                if (definition == typeof(Dictionary<,>) || definition == typeof(ConcurrentDictionary<,>))
                {
                    Type[] args = documentType.GetGenericArguments();
                    keyType = args[0];
                    valueType = args[1];
                    return true;
                }
            }

            keyType = null!;
            valueType = null!;
            return false;
        }

        private static object DeserializeDictionaryStrict<TKey, TValue>(JObject root, Type targetDictionaryType)
            where TKey : notnull
        {
            JsonSerializer serializer = JsonSerializer.Create(_settings);
            HashSet<TKey> seenKeys = new HashSet<TKey>(EqualityComparer<TKey>.Default);
            Func<TValue, TKey>? keySelector = TryBuildKeySelector<TKey, TValue>();
            Dictionary<TKey, TValue> result = new Dictionary<TKey, TValue>(root.Count);

            foreach (JProperty property in root.Properties())
            {
                TKey typedKey = ConvertDictionaryKeyGeneric<TKey>(property.Name);
                // 型変換後の論理キー衝突を辞書化前に検出し、後勝ち上書きによる消失を防ぐ。
                if (!seenKeys.Add(typedKey))
                {
                    throw new JsonSerializationException(
                        $"Duplicate logical collection key '{typedKey}' (from JSON key '{property.Name}')."
                    );
                }

                if (property.Value.Type == JTokenType.Null)
                    throw new JsonSerializationException($"Collection entry '{property.Name}' must not be null.");

                TValue? entity;
                using (JTokenReader entryReader = new JTokenReader(property.Value))
                    entity = serializer.Deserialize<TValue>(entryReader);

                if (entity is null)
                    throw new JsonSerializationException($"Collection entry '{property.Name}' must not be null.");

                if (keySelector is not null)
                {
                    TKey entityKey = keySelector(entity);
                    if (!EqualityComparer<TKey>.Default.Equals(typedKey, entityKey))
                    {
                        throw new JsonSerializationException(
                            $"Entity key '{entityKey}' does not match the provided key '{property.Name}'."
                        );
                    }
                }

                result[typedKey] = entity;
            }

            if (targetDictionaryType == typeof(ConcurrentDictionary<TKey, TValue>))
                return new ConcurrentDictionary<TKey, TValue>(result);
            return result;
        }

        private static TKey ConvertDictionaryKeyGeneric<TKey>(string rawKey)
            where TKey : notnull
        {
            if (typeof(TKey) == typeof(string))
                return (TKey)(object)rawKey;

            JObject probe = new JObject { [rawKey] = JValue.CreateNull() };
            JsonSerializer serializer = JsonSerializer.Create(_settings);
            using JTokenReader reader = new JTokenReader(probe);
            Dictionary<TKey, object?>? parsed = serializer.Deserialize<Dictionary<TKey, object?>>(reader);
            if (parsed is null || parsed.Count != 1)
                throw new JsonSerializationException($"Key '{rawKey}' is not valid for type '{typeof(TKey).Name}'.");

            foreach (TKey key in parsed.Keys)
                return key;

            throw new JsonSerializationException($"Key '{rawKey}' is not valid for type '{typeof(TKey).Name}'.");
        }

        private static Func<TValue, TKey>? TryBuildKeySelector<TKey, TValue>()
        {
            const BindingFlags declaredInstance =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (PropertyInfo property in typeof(TValue).GetProperties(declaredInstance))
            {
                if (
                    property.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false) && property.GetMethod is not null
                )
                    return entity => (TKey)property.GetValue(entity)!;
            }

            foreach (FieldInfo field in typeof(TValue).GetFields(declaredInstance))
            {
                if (field.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false))
                    return entity => (TKey)field.GetValue(entity)!;
            }

            return null;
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

                failureReason =
                    "Re-serialized bytes differ from the stored payload; JSON cannot represent this document losslessly (e.g. the payload was written by a newer schema).";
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
            throw new InvalidOperationException(
                $"Type '{documentType.Name}' does not resolve to an object contract; per-field editing applies to document objects only."
            );
        }

        private sealed class MemoryPackContractResolver : DefaultContractResolver
        {
            protected override List<MemberInfo> GetSerializableMembers(Type objectType)
            {
                List<MemberInfo> members = base.GetSerializableMembers(objectType);

                const BindingFlags nonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                foreach (PropertyInfo property in objectType.GetProperties(nonPublicInstance))
                {
                    if (
                        property.IsDefined(typeof(MemoryPackIncludeAttribute), inherit: true)
                        && !members.Contains(property)
                    )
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
