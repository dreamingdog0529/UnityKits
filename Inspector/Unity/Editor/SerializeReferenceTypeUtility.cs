using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Inspector.Editor
{
    public sealed class SerializeReferenceTypeCandidate
    {
        public SerializeReferenceTypeCandidate(
            Type type,
            string shortName,
            string displayName,
            string fullName,
            string category,
            bool hasDuplicateName
        )
        {
            Type = type;
            ShortName = shortName;
            DisplayName = displayName;
            FullName = fullName;
            Category = category;
            HasDuplicateName = hasDuplicateName;
        }

        public Type Type { get; }

        public string ShortName { get; }

        public string DisplayName { get; }

        public string FullName { get; }

        public string Category { get; }

        public bool HasDuplicateName { get; }

        public bool IsNullOption => Type == null;
    }

    public static class SerializeReferenceTypeUtility
    {
        public const string NullDisplayName = "<None>";

        private const BindingFlags SerializedFieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static Type ResolveManagedReferenceFieldType(SerializedProperty property)
        {
            if (property == null)
            {
                return null;
            }

            return ResolveUnityTypeName(property.managedReferenceFieldTypename);
        }

        public static Type ResolveManagedReferenceDynamicType(SerializedProperty property)
        {
            if (property == null)
            {
                return null;
            }

            return ResolveUnityTypeName(property.managedReferenceFullTypename);
        }

        public static Type ResolveUnityTypeName(string unityTypeName)
        {
            if (string.IsNullOrWhiteSpace(unityTypeName))
            {
                return null;
            }

            var separatorIndex = unityTypeName.IndexOf(' ');
            if (separatorIndex <= 0 || separatorIndex >= unityTypeName.Length - 1)
            {
                return Type.GetType(unityTypeName, throwOnError: false);
            }

            var assemblyName = unityTypeName.Substring(0, separatorIndex);
            var typeName = unityTypeName.Substring(separatorIndex + 1).Replace('/', '+');
            return Type.GetType($"{typeName}, {assemblyName}", throwOnError: false);
        }

        public static IReadOnlyList<Type> GetAssignableTypes(Type baseType)
        {
            var result = new List<Type>();
            if (baseType == null)
            {
                return result;
            }

            if (IsSelectableType(baseType))
            {
                result.Add(baseType);
            }

            var derived = TypeCache.GetTypesDerivedFrom(baseType);
            for (var i = 0; i < derived.Count; i++)
            {
                var candidate = derived[i];
                if (IsSelectableType(candidate))
                {
                    result.Add(candidate);
                }
            }

            return result;
        }

        public static IReadOnlyList<SerializeReferenceTypeCandidate> BuildCandidates(
            Type baseType,
            bool allowNull = true
        )
        {
            var types = GetAssignableTypes(baseType);
            return BuildCandidatesFromTypes(types, allowNull);
        }

        public static IReadOnlyList<SerializeReferenceTypeCandidate> BuildCandidatesFromTypes(
            IReadOnlyList<Type> types,
            bool allowNull = true
        )
        {
            var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (types != null)
            {
                for (var i = 0; i < types.Count; i++)
                {
                    var type = types[i];
                    if (type == null)
                    {
                        continue;
                    }

                    nameCounts.TryGetValue(type.Name, out var count);
                    nameCounts[type.Name] = count + 1;
                }
            }

            var list = new List<SerializeReferenceTypeCandidate>((types?.Count ?? 0) + (allowNull ? 1 : 0));
            if (types != null)
            {
                for (var i = 0; i < types.Count; i++)
                {
                    var type = types[i];
                    if (type == null)
                    {
                        continue;
                    }

                    var shortName = type.Name;
                    var hasDuplicate = nameCounts.TryGetValue(shortName, out var count) && count > 1;
                    var scope = BuildScopeLabel(type);
                    var displayName = hasDuplicate ? $"{shortName} ({scope})" : shortName;
                    var fullName = type.FullName ?? shortName;
                    var category = type.Namespace ?? string.Empty;

                    list.Add(
                        new SerializeReferenceTypeCandidate(
                            type,
                            shortName,
                            displayName,
                            fullName,
                            category,
                            hasDuplicate
                        )
                    );
                }
            }

            list.Sort(
                static (a, b) =>
                {
                    var cmp = StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
                    return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.FullName, b.FullName);
                }
            );

            if (allowNull)
            {
                list.Insert(
                    0,
                    new SerializeReferenceTypeCandidate(
                        null,
                        NullDisplayName,
                        NullDisplayName,
                        NullDisplayName,
                        string.Empty,
                        false
                    )
                );
            }

            return list;
        }

        public static IReadOnlyList<SerializeReferenceTypeCandidate> FilterCandidates(
            IReadOnlyList<SerializeReferenceTypeCandidate> candidates,
            string query
        )
        {
            if (candidates == null || candidates.Count == 0)
            {
                return Array.Empty<SerializeReferenceTypeCandidate>();
            }

            if (string.IsNullOrWhiteSpace(query))
            {
                return candidates;
            }

            var tokens = query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var filtered = new List<SerializeReferenceTypeCandidate>(candidates.Count);

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (MatchesAllTokens(candidate, tokens))
                {
                    filtered.Add(candidate);
                }
            }

            return filtered;
        }

        public static string GetDisplayLabel(
            Type currentType,
            IReadOnlyList<SerializeReferenceTypeCandidate> candidates
        )
        {
            if (currentType == null)
            {
                return NullDisplayName;
            }

            if (candidates != null)
            {
                for (var i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].Type == currentType)
                    {
                        return candidates[i].DisplayName;
                    }
                }
            }

            return currentType.Name;
        }

        public static object CreateInstancePreservingValues(
            Type targetType,
            object previousValue,
            bool preserveValues = true
        )
        {
            if (targetType == null)
            {
                return null;
            }

            if (previousValue != null && previousValue.GetType() == targetType)
            {
                return previousValue;
            }

            var newInstance = Activator.CreateInstance(targetType, nonPublic: true);
            if (preserveValues && previousValue != null && newInstance != null)
            {
                CopySerializedValues(previousValue, newInstance);
            }

            return newInstance;
        }

        public static bool AssignType(SerializedProperty property, Type targetType, bool preserveValues = true)
        {
            if (property == null || property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return false;
            }

            property.serializedObject.Update();
            var previousValue = property.managedReferenceValue;
            if (
                (previousValue == null && targetType == null)
                || (previousValue != null && previousValue.GetType() == targetType)
            )
            {
                return false;
            }

            var nextValue = CreateInstancePreservingValues(targetType, previousValue, preserveValues);
            property.managedReferenceValue = nextValue;
            property.isExpanded = nextValue != null;
            property.serializedObject.ApplyModifiedProperties();
            return true;
        }

        private static bool IsSelectableType(Type type)
        {
            if (
                type == null
                || type.IsAbstract
                || type.IsInterface
                || type.ContainsGenericParameters
                || typeof(UnityEngine.Object).IsAssignableFrom(type)
                || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                || !type.IsSerializable
            )
            {
                return false;
            }

            return HasParameterlessConstructor(type);
        }

        private static bool HasParameterlessConstructor(Type type)
        {
            if (type.IsValueType)
            {
                return true;
            }

            return type.GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null,
                    Type.EmptyTypes,
                    modifiers: null
                ) != null;
        }

        private static string BuildScopeLabel(Type type)
        {
            if (type.IsNested && type.DeclaringType != null)
            {
                var declaringChain = BuildDeclaringTypeChain(type.DeclaringType);
                return string.IsNullOrEmpty(type.Namespace) ? declaringChain : $"{type.Namespace}.{declaringChain}";
            }

            return string.IsNullOrEmpty(type.Namespace) ? "global" : type.Namespace;
        }

        private static string BuildDeclaringTypeChain(Type declaringType)
        {
            if (declaringType.IsNested && declaringType.DeclaringType != null)
            {
                return $"{BuildDeclaringTypeChain(declaringType.DeclaringType)}.{declaringType.Name}";
            }

            return declaringType.Name;
        }

        private static bool MatchesAllTokens(SerializeReferenceTypeCandidate candidate, string[] tokens)
        {
            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                var inDisplay = candidate.DisplayName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
                var inFull = candidate.FullName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!inDisplay && !inFull)
                {
                    return false;
                }
            }

            return true;
        }

        private static void CopySerializedValues(object source, object destination)
        {
            if (HasIncompatibleSharedField(source.GetType(), destination.GetType()))
            {
                CopyMatchingFieldsByReflection(source, destination);
                return;
            }

            try
            {
                var json = EditorJsonUtility.ToJson(source);
                if (!string.IsNullOrEmpty(json))
                {
                    EditorJsonUtility.FromJsonOverwrite(json, destination);
                    return;
                }
            }
            catch (ArgumentException)
            {
                // JSON 上書きが失敗した場合はリフレクションで互換フィールドのみ転写する
            }
            catch (InvalidOperationException)
            {
                // フォールバック
            }

            CopyMatchingFieldsByReflection(source, destination);
        }

        private static bool HasIncompatibleSharedField(Type sourceType, Type destinationType)
        {
            var sourceFields = CollectSerializedFields(sourceType);
            var destinationFields = CollectSerializedFields(destinationType);

            foreach (var pair in destinationFields)
            {
                if (
                    sourceFields.TryGetValue(pair.Key, out var srcField)
                    && !pair.Value.FieldType.IsAssignableFrom(srcField.FieldType)
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static void CopyMatchingFieldsByReflection(object source, object destination)
        {
            var sourceFields = CollectSerializedFields(source.GetType());
            var destinationFields = CollectSerializedFields(destination.GetType());

            foreach (var pair in destinationFields)
            {
                if (!sourceFields.TryGetValue(pair.Key, out var srcField))
                {
                    continue;
                }

                var value = srcField.GetValue(source);
                if (value == null)
                {
                    if (!pair.Value.FieldType.IsValueType)
                    {
                        pair.Value.SetValue(destination, null);
                    }

                    continue;
                }

                if (pair.Value.FieldType.IsInstanceOfType(value))
                {
                    pair.Value.SetValue(destination, value);
                }
            }
        }

        private static Dictionary<string, FieldInfo> CollectSerializedFields(Type type)
        {
            var map = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            var hierarchy = new Stack<Type>();
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                hierarchy.Push(current);
            }

            while (hierarchy.Count > 0)
            {
                var current = hierarchy.Pop();
                var fields = current.GetFields(SerializedFieldFlags);
                for (var i = 0; i < fields.Length; i++)
                {
                    var field = fields[i];
                    if (field.IsDefined(typeof(NonSerializedAttribute), inherit: false))
                    {
                        continue;
                    }

                    if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), inherit: false))
                    {
                        continue;
                    }

                    map[field.Name] = field;
                }
            }

            return map;
        }
    }
}
