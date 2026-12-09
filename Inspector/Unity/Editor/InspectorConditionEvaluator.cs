using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityKits.Inspector;

namespace UnityKits.Inspector.Editor
{
    public static class InspectorConditionEvaluator
    {
        private const BindingFlags MemberFlags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const double FloatComparisonTolerance = 1e-6;
        private const double DoubleComparisonTolerance = 1e-12;

        internal static bool IsSerializedObjectAlive(SerializedObject serializedObject)
        {
            return serializedObject != null && serializedObject.targetObject != null;
        }

        public static bool IsReadOnly(InspectorReadOnlyAttribute attribute, bool isPlaying)
        {
            if (attribute == null)
            {
                return false;
            }

            return !attribute.PlayModeOnly || isPlaying;
        }

        public static bool IsButtonEnabled(InspectorButtonAttribute attribute, bool isPlaying)
        {
            if (attribute == null)
            {
                return true;
            }

            return attribute.Mode switch
            {
                InspectorButtonMode.EditModeOnly => !isPlaying,
                InspectorButtonMode.PlayModeOnly => isPlaying,
                _ => true,
            };
        }

        public static bool EvaluateVisibility(SerializedProperty property, ConditionalVisibilityAttribute attribute)
        {
            if (attribute == null)
            {
                return true;
            }

            if (property == null || !IsSerializedObjectAlive(property.serializedObject))
            {
                return true;
            }

            if (property.serializedObject.isEditingMultipleObjects)
            {
                var targetObjects = property.serializedObject.targetObjects;
                var propertyPath = property.propertyPath;
                var hasAliveTarget = false;
                for (var i = 0; i < targetObjects.Length; i++)
                {
                    var rootTarget = targetObjects[i];
                    if (rootTarget == null)
                    {
                        continue;
                    }

                    hasAliveTarget = true;
                    var host = GetParentObjectForTarget(rootTarget, propertyPath);
                    if (EvaluateVisibility(host, attribute))
                    {
                        return true;
                    }
                }

                return !hasAliveTarget;
            }

            var singleHost = GetParentObject(property);
            return EvaluateVisibility(singleHost, attribute);
        }

        internal static bool EvaluateVisibility(
            SerializedProperty property,
            IReadOnlyList<ConditionalVisibilityAttribute> attributes
        )
        {
            if (attributes == null || attributes.Count == 0)
            {
                return true;
            }

            if (property == null || !IsSerializedObjectAlive(property.serializedObject))
            {
                return true;
            }

            if (property.serializedObject.isEditingMultipleObjects)
            {
                var targetObjects = property.serializedObject.targetObjects;
                var propertyPath = property.propertyPath;
                var hasAliveTarget = false;
                for (var i = 0; i < targetObjects.Length; i++)
                {
                    var rootTarget = targetObjects[i];
                    if (rootTarget == null)
                    {
                        continue;
                    }

                    hasAliveTarget = true;
                    var host = GetParentObjectForTarget(rootTarget, propertyPath);
                    if (EvaluateVisibilityAll(host, attributes))
                    {
                        return true;
                    }
                }

                return !hasAliveTarget;
            }

            var singleHost = GetParentObject(property);
            return EvaluateVisibilityAll(singleHost, attributes);
        }

        internal static bool EvaluateVisibility(
            UnityEngine.Object[] targets,
            IReadOnlyList<ConditionalVisibilityAttribute> attributes
        )
        {
            if (attributes == null || attributes.Count == 0 || targets == null || targets.Length == 0)
            {
                return true;
            }

            var hasAliveTarget = false;
            for (var i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (target == null)
                {
                    continue;
                }

                hasAliveTarget = true;
                if (EvaluateVisibilityAll(target, attributes))
                {
                    return true;
                }
            }

            return !hasAliveTarget;
        }

        public static bool EvaluateVisibility(object target, ConditionalVisibilityAttribute attribute)
        {
            if (attribute == null || target == null)
            {
                return true;
            }

            if (!TryGetMemberValue(target, attribute.MemberName, out var actualValue))
            {
                return true;
            }

            bool matched;
            if (attribute.HasExpectedValues)
            {
                matched = false;
                var expectedValues = attribute.ExpectedValues;
                for (var i = 0; i < expectedValues.Length; i++)
                {
                    if (ValuesEqual(actualValue, expectedValues[i]))
                    {
                        matched = true;
                        break;
                    }
                }
            }
            else
            {
                matched = IsTruthy(actualValue);
            }

            return attribute.Invert ? !matched : matched;
        }

        public static object GetParentObject(SerializedProperty property)
        {
            if (property == null || !IsSerializedObjectAlive(property.serializedObject))
            {
                return null;
            }

            return GetParentObjectForTarget(property.serializedObject.targetObject, property.propertyPath);
        }

        public static FieldInfo FindFieldInHierarchy(Type type, string fieldName)
        {
            if (type == null || string.IsNullOrEmpty(fieldName))
            {
                return null;
            }

            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                var field = current.GetField(
                    fieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
                );
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        public static void InvokeButton(MethodInfo method, UnityEngine.Object[] targets, string undoLabel)
        {
            if (method == null || method.IsGenericMethod || method.ContainsGenericParameters)
            {
                return;
            }

            if (method.IsStatic)
            {
                try
                {
                    method.Invoke(null, null);
                }
                catch (TargetInvocationException ex)
                {
                    Debug.LogException(ex.InnerException ?? ex);
                }

                return;
            }

            if (targets == null || targets.Length == 0)
            {
                return;
            }

            var aliveTargets = CollectAliveTargets(targets);
            if (aliveTargets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(aliveTargets, string.IsNullOrWhiteSpace(undoLabel) ? method.Name : undoLabel);

            for (var i = 0; i < aliveTargets.Length; i++)
            {
                var target = aliveTargets[i];
                try
                {
                    method.Invoke(target, null);
                }
                catch (TargetInvocationException ex)
                {
                    Debug.LogException(ex.InnerException ?? ex, target);
                    continue;
                }

                EditorUtility.SetDirty(target);
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }
        }

        private static bool EvaluateVisibilityAll(
            object target,
            IReadOnlyList<ConditionalVisibilityAttribute> attributes
        )
        {
            for (var i = 0; i < attributes.Count; i++)
            {
                if (!EvaluateVisibility(target, attributes[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static object GetParentObjectForTarget(UnityEngine.Object rootTarget, string propertyPath)
        {
            if (rootTarget == null)
            {
                return null;
            }

            if (string.IsNullOrEmpty(propertyPath))
            {
                return rootTarget;
            }

            if (propertyPath.IndexOf('.') < 0 && propertyPath.IndexOf('[') < 0)
            {
                return rootTarget;
            }

            object current = rootTarget;
            var normalizedPath = propertyPath.Replace(".Array.data[", "[");
            var segments = normalizedPath.Split('.');
            if (segments.Length <= 1)
            {
                return current;
            }

            for (var i = 0; i < segments.Length - 1 && current != null; i++)
            {
                var segment = segments[i];
                var bracketIndex = segment.IndexOf('[');
                if (bracketIndex >= 0)
                {
                    var closeBracketIndex = segment.IndexOf(']', bracketIndex + 1);
                    if (closeBracketIndex < 0)
                    {
                        return null;
                    }

                    var fieldName = segment.Substring(0, bracketIndex);
                    var indexText = segment.Substring(bracketIndex + 1, closeBracketIndex - bracketIndex - 1);
                    current = GetFieldValueInHierarchy(current, fieldName);
                    if (current != null && int.TryParse(indexText, out var elementIndex))
                    {
                        current = GetElementAt(current, elementIndex);
                    }
                    else
                    {
                        return null;
                    }
                }
                else
                {
                    current = GetFieldValueInHierarchy(current, segment);
                }
            }

            return current;
        }

        private static UnityEngine.Object[] CollectAliveTargets(UnityEngine.Object[] targets)
        {
            var aliveCount = 0;
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null)
                {
                    aliveCount++;
                }
            }

            if (aliveCount == 0)
            {
                return Array.Empty<UnityEngine.Object>();
            }

            if (aliveCount == targets.Length)
            {
                return targets;
            }

            var alive = new UnityEngine.Object[aliveCount];
            var index = 0;
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null)
                {
                    alive[index++] = targets[i];
                }
            }

            return alive;
        }

        private static bool TryGetMemberValue(object target, string memberName, out object value)
        {
            value = null;
            if (target == null || string.IsNullOrWhiteSpace(memberName))
            {
                return false;
            }

            for (var type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                var field = type.GetField(memberName, MemberFlags | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    try
                    {
                        value = field.GetValue(field.IsStatic ? null : target);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        LogMemberAccessWarning(target, memberName, ex);
                        return false;
                    }
                }

                var property = type.GetProperty(memberName, MemberFlags | BindingFlags.DeclaredOnly);
                if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
                {
                    var getter = property.GetGetMethod(nonPublic: true);
                    if (getter != null)
                    {
                        try
                        {
                            value = property.GetValue(getter.IsStatic ? null : target);
                            return true;
                        }
                        catch (Exception ex)
                        {
                            LogMemberAccessWarning(target, memberName, ex);
                            return false;
                        }
                    }
                }

                var method = type.GetMethod(
                    memberName,
                    MemberFlags | BindingFlags.DeclaredOnly,
                    binder: null,
                    Type.EmptyTypes,
                    modifiers: null
                );
                if (
                    method != null
                    && !method.IsGenericMethod
                    && !method.ContainsGenericParameters
                    && method.ReturnType != typeof(void)
                )
                {
                    try
                    {
                        value = method.Invoke(method.IsStatic ? null : target, null);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        LogMemberAccessWarning(target, memberName, ex);
                        return false;
                    }
                }
            }

            return false;
        }

        private static void LogMemberAccessWarning(object target, string memberName, Exception ex)
        {
            var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            Debug.LogWarning(
                $"[UnityKits.Inspector] Failed to evaluate member '{memberName}' on '{target.GetType().Name}': "
                    + inner.Message
            );
        }

        private static object GetFieldValueInHierarchy(object instance, string fieldName)
        {
            var field = FindFieldInHierarchy(instance.GetType(), fieldName);
            return field?.GetValue(instance);
        }

        private static object GetElementAt(object collection, int index)
        {
            if (index < 0)
            {
                return null;
            }

            if (collection is IList list)
            {
                return index < list.Count ? list[index] : null;
            }

            if (collection is IEnumerable enumerable)
            {
                var currentIndex = 0;
                foreach (var item in enumerable)
                {
                    if (currentIndex == index)
                    {
                        return item;
                    }

                    currentIndex++;
                }
            }

            return null;
        }

        private static bool IsTruthy(object value)
        {
            return value switch
            {
                null => false,
                bool b => b,
                UnityEngine.Object unityObject => unityObject != null,
                string s => !string.IsNullOrEmpty(s),
                sbyte v => v != 0,
                byte v => v != 0,
                short v => v != 0,
                ushort v => v != 0,
                int v => v != 0,
                uint v => v != 0,
                long v => v != 0,
                ulong v => v != 0,
                float v => !Mathf.Approximately(v, 0f),
                double v => v != 0d,
                decimal v => v != 0m,
                Enum e => Enum.GetUnderlyingType(e.GetType()) == typeof(ulong)
                    ? Convert.ToUInt64(e) != 0UL
                    : Convert.ToInt64(e) != 0L,
                _ => true,
            };
        }

        private static bool ValuesEqual(object actual, object expected)
        {
            var actualIsNull = IsNullOrDestroyed(actual);
            var expectedIsNull = IsNullOrDestroyed(expected);
            if (actualIsNull && expectedIsNull)
            {
                return true;
            }

            if (actualIsNull || expectedIsNull)
            {
                return false;
            }

            if (Equals(actual, expected))
            {
                return true;
            }

            if (actual is Enum actualEnum && expected is Enum expectedEnum)
            {
                if (actualEnum.GetType() != expectedEnum.GetType())
                {
                    return false;
                }

                return Enum.GetUnderlyingType(actualEnum.GetType()) == typeof(ulong)
                    ? Convert.ToUInt64(actualEnum) == Convert.ToUInt64(expectedEnum)
                    : Convert.ToInt64(actualEnum) == Convert.ToInt64(expectedEnum);
            }

            if (
                actual is Enum actualEnumValue
                && TryExtractInteger(expected, out var expSigned, out var expUnsigned, out var expIsUnsigned)
            )
            {
                return EnumEqualsInteger(actualEnumValue, expSigned, expUnsigned, expIsUnsigned);
            }

            if (
                expected is Enum expectedEnumValue
                && TryExtractInteger(actual, out var actSigned, out var actUnsigned, out var actIsUnsigned)
            )
            {
                return EnumEqualsInteger(expectedEnumValue, actSigned, actUnsigned, actIsUnsigned);
            }

            if (IsNumeric(actual) && IsNumeric(expected))
            {
                return AreNumericValuesEqual(actual, expected);
            }

            return false;
        }

        private static bool IsNullOrDestroyed(object value)
        {
            if (value == null)
            {
                return true;
            }

            return value is UnityEngine.Object unityObject && unityObject == null;
        }

        private static bool EnumEqualsInteger(Enum enumValue, long signedValue, ulong unsignedValue, bool isUnsigned)
        {
            if (Enum.GetUnderlyingType(enumValue.GetType()) == typeof(ulong))
            {
                var enumUnsigned = Convert.ToUInt64(enumValue);
                return isUnsigned
                    ? enumUnsigned == unsignedValue
                    : signedValue >= 0 && enumUnsigned == (ulong)signedValue;
            }

            var enumSigned = Convert.ToInt64(enumValue);
            return isUnsigned ? enumSigned >= 0 && (ulong)enumSigned == unsignedValue : enumSigned == signedValue;
        }

        private static bool IsNumeric(object value)
        {
            return value
                is sbyte
                    or byte
                    or short
                    or ushort
                    or int
                    or uint
                    or long
                    or ulong
                    or float
                    or double
                    or decimal;
        }

        private static bool TryExtractInteger(
            object value,
            out long signedValue,
            out ulong unsignedValue,
            out bool isUnsigned
        )
        {
            switch (value)
            {
                case sbyte v:
                    signedValue = v;
                    unsignedValue = 0;
                    isUnsigned = false;
                    return true;
                case short v:
                    signedValue = v;
                    unsignedValue = 0;
                    isUnsigned = false;
                    return true;
                case int v:
                    signedValue = v;
                    unsignedValue = 0;
                    isUnsigned = false;
                    return true;
                case long v:
                    signedValue = v;
                    unsignedValue = 0;
                    isUnsigned = false;
                    return true;
                case byte v:
                    signedValue = 0;
                    unsignedValue = v;
                    isUnsigned = true;
                    return true;
                case ushort v:
                    signedValue = 0;
                    unsignedValue = v;
                    isUnsigned = true;
                    return true;
                case uint v:
                    signedValue = 0;
                    unsignedValue = v;
                    isUnsigned = true;
                    return true;
                case ulong v:
                    signedValue = 0;
                    unsignedValue = v;
                    isUnsigned = true;
                    return true;
                default:
                    signedValue = 0;
                    unsignedValue = 0;
                    isUnsigned = false;
                    return false;
            }
        }

        private static bool AreNumericValuesEqual(object left, object right)
        {
            if (
                TryExtractInteger(left, out var leftSigned, out var leftUnsigned, out var leftIsUnsigned)
                && TryExtractInteger(right, out var rightSigned, out var rightUnsigned, out var rightIsUnsigned)
            )
            {
                if (leftIsUnsigned == rightIsUnsigned)
                {
                    return leftIsUnsigned ? leftUnsigned == rightUnsigned : leftSigned == rightSigned;
                }

                return leftIsUnsigned
                    ? rightSigned >= 0 && leftUnsigned == (ulong)rightSigned
                    : leftSigned >= 0 && (ulong)leftSigned == rightUnsigned;
            }

            if (
                (left is decimal || right is decimal)
                && left is not (float or double)
                && right is not (float or double)
            )
            {
                return Convert.ToDecimal(left) == Convert.ToDecimal(right);
            }

            var leftDouble = Convert.ToDouble(left);
            var rightDouble = Convert.ToDouble(right);
            if (double.IsNaN(leftDouble) || double.IsNaN(rightDouble))
            {
                return false;
            }

            if (double.IsInfinity(leftDouble) || double.IsInfinity(rightDouble))
            {
                return leftDouble == rightDouble;
            }

            var tolerance = left is float || right is float ? FloatComparisonTolerance : DoubleComparisonTolerance;
            var scale = Math.Max(1.0, Math.Max(Math.Abs(leftDouble), Math.Abs(rightDouble)));
            return Math.Abs(leftDouble - rightDouble) <= tolerance * scale;
        }
    }
}
