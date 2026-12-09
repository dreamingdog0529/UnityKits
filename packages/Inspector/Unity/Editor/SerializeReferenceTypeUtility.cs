using System;
using System.Collections;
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
        internal const string MixedValuesDisplayName = "—";

        private const int MaxCloneDepth = 16;

        private const BindingFlags SerializedFieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private static readonly char[] SearchTokenSeparators = { ' ' };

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
            var uniqueTypes = new List<Type>(types?.Count ?? 0);
            var seenTypes = new HashSet<Type>();
            var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (types != null)
            {
                for (var i = 0; i < types.Count; i++)
                {
                    var type = types[i];
                    if (type == null || !seenTypes.Add(type))
                    {
                        continue;
                    }

                    uniqueTypes.Add(type);
                    nameCounts.TryGetValue(type.Name, out var count);
                    nameCounts[type.Name] = count + 1;
                }
            }

            var list = new List<SerializeReferenceTypeCandidate>(uniqueTypes.Count + (allowNull ? 1 : 0));
            for (var i = 0; i < uniqueTypes.Count; i++)
            {
                var type = uniqueTypes[i];
                var shortName = type.Name;
                var hasDuplicate = nameCounts.TryGetValue(shortName, out var count) && count > 1;
                var scope = BuildScopeLabel(type);
                var displayName = hasDuplicate ? $"{shortName} ({scope})" : shortName;
                var fullName = type.FullName ?? shortName;
                var category = type.Namespace ?? string.Empty;

                list.Add(
                    new SerializeReferenceTypeCandidate(type, shortName, displayName, fullName, category, hasDuplicate)
                );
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

            var tokens = query.Split(SearchTokenSeparators, StringSplitOptions.RemoveEmptyEntries);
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

            object newInstance;
            try
            {
                newInstance = Activator.CreateInstance(targetType, nonPublic: true);
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Debug.LogException(inner);
                return null;
            }

            if (preserveValues && previousValue != null && newInstance != null)
            {
                CopySerializedValues(previousValue, newInstance);
            }

            return newInstance;
        }

        public static bool AssignType(SerializedProperty property, Type targetType, bool preserveValues = true)
        {
            if (
                property == null
                || property.propertyType != SerializedPropertyType.ManagedReference
                || !InspectorConditionEvaluator.IsSerializedObjectAlive(property.serializedObject)
            )
            {
                return false;
            }

            if (!property.serializedObject.isEditingMultipleObjects)
            {
                return AssignTypeSingle(property, targetType, preserveValues);
            }

            var targetObjects = property.serializedObject.targetObjects;
            var propertyPath = property.propertyPath;
            var modified = false;

            for (var i = 0; i < targetObjects.Length; i++)
            {
                var target = targetObjects[i];
                if (target == null)
                {
                    continue;
                }

                using var singleSo = new SerializedObject(target);
                var singleProp = singleSo.FindProperty(propertyPath);
                if (singleProp == null || singleProp.propertyType != SerializedPropertyType.ManagedReference)
                {
                    continue;
                }

                if (AssignTypeSingle(singleProp, targetType, preserveValues))
                {
                    modified = true;
                }
            }

            if (modified)
            {
                property.serializedObject.Update();
            }

            return modified;
        }

        private static bool AssignTypeSingle(SerializedProperty property, Type targetType, bool preserveValues)
        {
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
            if (targetType != null && nextValue == null)
            {
                return false;
            }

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
                || type.IsValueType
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
            var sourceFields = CollectSerializedFields(source.GetType());
            var destinationFields = CollectSerializedFields(destination.GetType());

            if (HasIncompatibleSharedField(sourceFields, destinationFields))
            {
                CopyMatchingFieldsByReflection(source, destination, sourceFields, destinationFields);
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

            CopyMatchingFieldsByReflection(source, destination, sourceFields, destinationFields);
        }

        private static bool HasIncompatibleSharedField(
            Dictionary<string, FieldInfo> sourceFields,
            Dictionary<string, FieldInfo> destinationFields
        )
        {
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

        private static void CopyMatchingFieldsByReflection(
            object source,
            object destination,
            Dictionary<string, FieldInfo> sourceFields,
            Dictionary<string, FieldInfo> destinationFields
        )
        {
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

                if (!pair.Value.FieldType.IsInstanceOfType(value))
                {
                    continue;
                }

                if (TryCloneFieldValue(value, 0, out var clonedValue))
                {
                    pair.Value.SetValue(destination, clonedValue);
                }
            }
        }

        // Undo 履歴上の旧インスタンスと参照を共有しないよう、参照型フィールドはディープコピーを試みる
        private static bool TryCloneFieldValue(object value, int depth, out object cloned)
        {
            if (value == null)
            {
                cloned = null;
                return true;
            }

            var valueType = value.GetType();
            if (valueType.IsValueType || value is string || value is UnityEngine.Object)
            {
                cloned = value;
                return true;
            }

            if (depth >= MaxCloneDepth)
            {
                cloned = null;
                return false;
            }

            if (value is Array sourceArray)
            {
                return TryCloneArray(sourceArray, depth, out cloned);
            }

            if (valueType.IsGenericType && valueType.GetGenericTypeDefinition() == typeof(List<>))
            {
                return TryCloneList(valueType, (IList)value, depth, out cloned);
            }

            if (!valueType.IsAbstract && valueType.IsSerializable && HasParameterlessConstructor(valueType))
            {
                try
                {
                    var json = EditorJsonUtility.ToJson(value);
                    var copy = Activator.CreateInstance(valueType, nonPublic: true);
                    if (copy != null && !string.IsNullOrEmpty(json))
                    {
                        EditorJsonUtility.FromJsonOverwrite(json, copy);
                        cloned = copy;
                        return true;
                    }
                }
                catch (Exception)
                {
                    cloned = null;
                    return false;
                }
            }

            cloned = null;
            return false;
        }

        private static bool TryCloneArray(Array sourceArray, int depth, out object cloned)
        {
            if (sourceArray.Rank != 1)
            {
                cloned = null;
                return false;
            }

            var elementType = sourceArray.GetType().GetElementType();
            if (elementType == null)
            {
                cloned = null;
                return false;
            }

            var length = sourceArray.Length;
            var copy = Array.CreateInstance(elementType, length);
            for (var i = 0; i < length; i++)
            {
                var element = sourceArray.GetValue(i);
                if (!TryCloneFieldValue(element, depth + 1, out var clonedElement))
                {
                    cloned = null;
                    return false;
                }

                copy.SetValue(clonedElement, i);
            }

            cloned = copy;
            return true;
        }

        private static bool TryCloneList(Type listType, IList sourceList, int depth, out object cloned)
        {
            IList copy;
            try
            {
                copy = (IList)Activator.CreateInstance(listType);
            }
            catch (Exception)
            {
                cloned = null;
                return false;
            }

            if (copy == null)
            {
                cloned = null;
                return false;
            }

            for (var i = 0; i < sourceList.Count; i++)
            {
                if (!TryCloneFieldValue(sourceList[i], depth + 1, out var clonedElement))
                {
                    cloned = null;
                    return false;
                }

                copy.Add(clonedElement);
            }

            cloned = copy;
            return true;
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
                    if (field.IsInitOnly || field.IsDefined(typeof(NonSerializedAttribute), inherit: false))
                    {
                        continue;
                    }

                    if (
                        !field.IsPublic
                        && !field.IsDefined(typeof(SerializeField), inherit: false)
                        && !field.IsDefined(typeof(SerializeReference), inherit: false)
                    )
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
