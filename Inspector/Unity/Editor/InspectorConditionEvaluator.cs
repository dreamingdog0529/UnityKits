using System;
using System.Collections;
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

            var host = GetParentObject(property);
            return EvaluateVisibility(host, attribute);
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
            if (property == null || property.serializedObject == null)
            {
                return null;
            }

            object current = property.serializedObject.targetObject;
            if (current == null)
            {
                return null;
            }

            var normalizedPath = property.propertyPath.Replace(".Array.data[", "[");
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
                    var fieldName = segment.Substring(0, bracketIndex);
                    var indexText = segment.Substring(bracketIndex + 1, segment.Length - bracketIndex - 2);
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
            if (method == null)
            {
                return;
            }

            if (method.IsStatic)
            {
                method.Invoke(null, null);
                return;
            }

            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, string.IsNullOrWhiteSpace(undoLabel) ? method.Name : undoLabel);

            for (var i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (target == null)
                {
                    continue;
                }

                method.Invoke(target, null);
                EditorUtility.SetDirty(target);
            }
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
                    value = field.GetValue(field.IsStatic ? null : target);
                    return true;
                }

                var property = type.GetProperty(memberName, MemberFlags | BindingFlags.DeclaredOnly);
                if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
                {
                    value = property.GetValue(property.GetMethod.IsStatic ? null : target);
                    return true;
                }

                var method = type.GetMethod(
                    memberName,
                    MemberFlags | BindingFlags.DeclaredOnly,
                    binder: null,
                    Type.EmptyTypes,
                    modifiers: null
                );
                if (method != null && method.ReturnType != typeof(void))
                {
                    value = method.Invoke(method.IsStatic ? null : target, null);
                    return true;
                }
            }

            return false;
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
                int i => i != 0,
                float f => !Mathf.Approximately(f, 0f),
                Enum e => Convert.ToInt64(e) != 0,
                _ => true,
            };
        }

        private static bool ValuesEqual(object actual, object expected)
        {
            if (actual == null && expected == null)
            {
                return true;
            }

            if (actual == null || expected == null)
            {
                return false;
            }

            if (Equals(actual, expected))
            {
                return true;
            }

            if (actual is Enum && expected is Enum)
            {
                return actual.GetType() == expected.GetType() && Convert.ToInt64(actual) == Convert.ToInt64(expected);
            }

            if (actual is Enum && expected is int expectedInt)
            {
                return Convert.ToInt64(actual) == expectedInt;
            }

            return false;
        }
    }
}
