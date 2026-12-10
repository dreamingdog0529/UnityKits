using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.Localization
{
    public static class TextArgs
    {
        public static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>(0);

        public static IReadOnlyDictionary<string, object?> From((string Key, object? Value) arg1)
        {
            return new Dictionary<string, object?>(1, StringComparer.Ordinal) { [arg1.Key] = arg1.Value };
        }

        public static IReadOnlyDictionary<string, object?> From(
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2
        )
        {
            return new Dictionary<string, object?>(2, StringComparer.Ordinal)
            {
                [arg1.Key] = arg1.Value,
                [arg2.Key] = arg2.Value,
            };
        }

        public static IReadOnlyDictionary<string, object?> From(
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3
        )
        {
            return new Dictionary<string, object?>(3, StringComparer.Ordinal)
            {
                [arg1.Key] = arg1.Value,
                [arg2.Key] = arg2.Value,
                [arg3.Key] = arg3.Value,
            };
        }

        public static IReadOnlyDictionary<string, object?> From(
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3,
            (string Key, object? Value) arg4
        )
        {
            return new Dictionary<string, object?>(4, StringComparer.Ordinal)
            {
                [arg1.Key] = arg1.Value,
                [arg2.Key] = arg2.Value,
                [arg3.Key] = arg3.Value,
                [arg4.Key] = arg4.Value,
            };
        }

        public static IReadOnlyDictionary<string, object?> From(params (string Key, object? Value)[] args)
        {
            if (args is null || args.Length == 0)
            {
                return Empty;
            }

            var result = new Dictionary<string, object?>(args.Length, StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                result[args[i].Key] = args[i].Value;
            }

            return result;
        }

        public static IReadOnlyDictionary<string, object?> FromObject(object? value)
        {
            if (value is null)
            {
                return Empty;
            }

            if (value is IReadOnlyDictionary<string, object?> readOnlyDict)
            {
                return readOnlyDict;
            }

            if (value is IDictionary<string, object?> dict)
            {
                var copy = new Dictionary<string, object?>(dict.Count, StringComparer.Ordinal);
                foreach (var pair in dict)
                {
                    copy[pair.Key] = pair.Value;
                }

                return copy;
            }

            var properties = value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
            var result = new Dictionary<string, object?>(properties.Length, StringComparer.Ordinal);
            for (var i = 0; i < properties.Length; i++)
            {
                var prop = properties[i];
                if (prop.CanRead && prop.GetIndexParameters().Length == 0)
                {
                    result[prop.Name] = prop.GetValue(value);
                }
            }

            return result;
        }
    }
}
