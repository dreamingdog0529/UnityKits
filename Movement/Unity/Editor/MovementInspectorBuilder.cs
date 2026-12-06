using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement.Editor
{
    public static class MovementInspectorBuilder
    {
        private const BindingFlags MemberFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static VisualElement Build(SerializedObject serializedObject, UnityEngine.Object[] targets)
        {
            var root = new VisualElement();
            if (serializedObject == null || serializedObject.targetObject == null)
            {
                return root;
            }

            var refreshCallbacks = new List<Action>();

            var scriptProperty = serializedObject.FindProperty("m_Script");
            if (scriptProperty != null)
            {
                var scriptField = new PropertyField(scriptProperty);
                scriptField.SetEnabled(false);
                root.Add(scriptField);
            }

            var targetType = serializedObject.targetObject.GetType();
            var groupContainers = new Dictionary<string, VisualElement>(StringComparer.Ordinal);

            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (string.Equals(iterator.name, "m_Script", StringComparison.Ordinal))
                {
                    continue;
                }

                var propertyCopy = iterator.Copy();
                var field = InspectorConditionEvaluator.FindFieldInHierarchy(targetType, propertyCopy.name);
                AddPropertyElement(root, groupContainers, propertyCopy, field, refreshCallbacks);
            }

            AddButtonElements(root, groupContainers, serializedObject, targets, targetType, refreshCallbacks);

            void RefreshAll()
            {
                serializedObject.UpdateIfRequiredOrScript();
                for (var i = 0; i < refreshCallbacks.Count; i++)
                {
                    refreshCallbacks[i].Invoke();
                }
            }

            RefreshAll();
            root.TrackSerializedObjectValue(serializedObject, _ => RefreshAll());
            return root;
        }

        internal static void BuildChildProperties(SerializedProperty parentProperty, VisualElement container)
        {
            if (parentProperty == null || container == null)
            {
                return;
            }

            container.Clear();
            var refreshCallbacks = new List<Action>();
            var groupContainers = new Dictionary<string, VisualElement>(StringComparer.Ordinal);
            var hostType = ResolveChildHostType(parentProperty);

            var iterator = parentProperty.Copy();
            var endProperty = iterator.GetEndProperty();
            if (iterator.NextVisible(enterChildren: true))
            {
                while (!SerializedProperty.EqualContents(iterator, endProperty))
                {
                    var childCopy = iterator.Copy();
                    var field =
                        hostType != null
                            ? InspectorConditionEvaluator.FindFieldInHierarchy(hostType, childCopy.name)
                            : null;
                    AddPropertyElement(container, groupContainers, childCopy, field, refreshCallbacks);

                    if (!iterator.NextVisible(enterChildren: false))
                    {
                        break;
                    }
                }
            }

            void RefreshChildren()
            {
                for (var i = 0; i < refreshCallbacks.Count; i++)
                {
                    refreshCallbacks[i].Invoke();
                }
            }

            RefreshChildren();
            if (refreshCallbacks.Count > 0)
            {
                container.TrackSerializedObjectValue(parentProperty.serializedObject, _ => RefreshChildren());
            }

            container.Bind(parentProperty.serializedObject);
        }

        private static void AddPropertyElement(
            VisualElement root,
            Dictionary<string, VisualElement> groupContainers,
            SerializedProperty property,
            FieldInfo field,
            List<Action> refreshCallbacks
        )
        {
            var groupAttr = field?.GetCustomAttribute<InspectorGroupAttribute>(inherit: true);
            var readOnlyAttr = field?.GetCustomAttribute<InspectorReadOnlyAttribute>(inherit: true);
            var conditionAttr = field?.GetCustomAttribute<ConditionalVisibilityAttribute>(inherit: true);
            var parent = GetOrCreateContainer(root, groupContainers, groupAttr);

            VisualElement element;
            if (ShouldRenderGroupedNestedObject(property, field))
            {
                element = BuildGroupedNestedProperty(property, field.FieldType, refreshCallbacks);
            }
            else
            {
                var propertyField = new PropertyField(property);
                element = propertyField;
            }

            if (readOnlyAttr != null)
            {
                refreshCallbacks.Add(() =>
                    element.SetEnabled(
                        !InspectorConditionEvaluator.IsReadOnly(readOnlyAttr, EditorApplication.isPlaying)
                    )
                );
            }

            if (conditionAttr != null)
            {
                var trackedProperty = property.Copy();
                refreshCallbacks.Add(() =>
                {
                    var visible = InspectorConditionEvaluator.EvaluateVisibility(trackedProperty, conditionAttr);
                    element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                });
            }

            parent.Add(element);
        }

        private static VisualElement BuildGroupedNestedProperty(
            SerializedProperty property,
            Type fieldType,
            List<Action> refreshCallbacks
        )
        {
            var foldout = new Foldout { text = property.displayName, value = property.isExpanded };
            foldout.RegisterValueChangedCallback(evt => property.isExpanded = evt.newValue);

            var nestedGroups = new Dictionary<string, VisualElement>(StringComparer.Ordinal);
            var iterator = property.Copy();
            var endProperty = iterator.GetEndProperty();
            if (iterator.NextVisible(enterChildren: true))
            {
                while (!SerializedProperty.EqualContents(iterator, endProperty))
                {
                    var childCopy = iterator.Copy();
                    var childField = InspectorConditionEvaluator.FindFieldInHierarchy(fieldType, childCopy.name);
                    AddPropertyElement(foldout, nestedGroups, childCopy, childField, refreshCallbacks);

                    if (!iterator.NextVisible(enterChildren: false))
                    {
                        break;
                    }
                }
            }

            return foldout;
        }

        private static void AddButtonElements(
            VisualElement root,
            Dictionary<string, VisualElement> groupContainers,
            SerializedObject serializedObject,
            UnityEngine.Object[] targets,
            Type targetType,
            List<Action> refreshCallbacks
        )
        {
            var methods = CollectButtonMethods(targetType);
            for (var i = 0; i < methods.Count; i++)
            {
                var method = methods[i];
                var buttonAttr = method.GetCustomAttribute<InspectorButtonAttribute>(inherit: true);
                if (buttonAttr == null)
                {
                    continue;
                }

                var groupAttr = method.GetCustomAttribute<InspectorGroupAttribute>(inherit: true);
                var conditionAttr = method.GetCustomAttribute<ConditionalVisibilityAttribute>(inherit: true);
                var parent = GetOrCreateContainer(root, groupContainers, groupAttr);

                var label = string.IsNullOrWhiteSpace(buttonAttr.Label)
                    ? ObjectNames.NicifyVariableName(method.Name)
                    : buttonAttr.Label;

                var capturedMethod = method;
                var capturedLabel = label;
                var button = new Button(() =>
                {
                    InspectorConditionEvaluator.InvokeButton(capturedMethod, targets, capturedLabel);
                    serializedObject.Update();
                })
                {
                    text = label,
                };
                button.style.marginTop = 2f;
                button.style.marginBottom = 2f;

                refreshCallbacks.Add(() =>
                    button.SetEnabled(
                        InspectorConditionEvaluator.IsButtonEnabled(buttonAttr, EditorApplication.isPlaying)
                    )
                );

                if (conditionAttr != null)
                {
                    refreshCallbacks.Add(() =>
                    {
                        var visible = InspectorConditionEvaluator.EvaluateVisibility(
                            serializedObject.targetObject,
                            conditionAttr
                        );
                        button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    });
                }

                parent.Add(button);
            }
        }

        private static List<MethodInfo> CollectButtonMethods(Type targetType)
        {
            var result = new List<MethodInfo>();
            var hierarchy = new Stack<Type>();
            for (var current = targetType; current != null && current != typeof(object); current = current.BaseType)
            {
                hierarchy.Push(current);
            }

            while (hierarchy.Count > 0)
            {
                var current = hierarchy.Pop();
                var methods = current.GetMethods(MemberFlags);
                for (var i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    if (method.GetParameters().Length != 0)
                    {
                        continue;
                    }

                    if (method.IsDefined(typeof(InspectorButtonAttribute), inherit: true))
                    {
                        result.Add(method);
                    }
                }
            }

            return result;
        }

        private static VisualElement GetOrCreateContainer(
            VisualElement root,
            Dictionary<string, VisualElement> groupContainers,
            InspectorGroupAttribute groupAttr
        )
        {
            if (groupAttr == null)
            {
                return root;
            }

            if (groupContainers.TryGetValue(groupAttr.GroupName, out var existing))
            {
                return existing;
            }

            var box = new VisualElement();
            box.style.marginTop = 4f;
            box.style.marginBottom = 4f;
            box.style.paddingTop = 4f;
            box.style.paddingBottom = 4f;
            box.style.paddingLeft = 6f;
            box.style.paddingRight = 6f;
            box.style.borderTopWidth = 1f;
            box.style.borderBottomWidth = 1f;
            box.style.borderLeftWidth = 1f;
            box.style.borderRightWidth = 1f;
            box.style.borderTopLeftRadius = 3f;
            box.style.borderTopRightRadius = 3f;
            box.style.borderBottomLeftRadius = 3f;
            box.style.borderBottomRightRadius = 3f;
            var borderColor = new Color(0f, 0f, 0f, 0.25f);
            box.style.borderTopColor = borderColor;
            box.style.borderBottomColor = borderColor;
            box.style.borderLeftColor = borderColor;
            box.style.borderRightColor = borderColor;

            VisualElement content;
            if (groupAttr.Foldable)
            {
                var foldout = new Foldout { text = groupAttr.GroupName, value = groupAttr.DefaultExpanded };
                box.Add(foldout);
                content = foldout;
            }
            else
            {
                var header = new Label(groupAttr.GroupName);
                header.style.unityFontStyleAndWeight = FontStyle.Bold;
                header.style.marginBottom = 3f;
                box.Add(header);
                content = box;
            }

            root.Add(box);
            groupContainers.Add(groupAttr.GroupName, content);
            return content;
        }

        private static bool ShouldRenderGroupedNestedObject(SerializedProperty property, FieldInfo field)
        {
            if (property == null || field == null)
            {
                return false;
            }

            if (property.propertyType != SerializedPropertyType.Generic || property.isArray)
            {
                return false;
            }

            if (field.IsDefined(typeof(SubclassSelectorAttribute), inherit: true))
            {
                return false;
            }

            var type = field.FieldType;
            if (type == null || type.IsPrimitive || type.IsEnum || typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                return false;
            }

            return TypeHasInspectorGroupFields(type);
        }

        private static bool TypeHasInspectorGroupFields(Type type)
        {
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                var fields = current.GetFields(MemberFlags);
                for (var i = 0; i < fields.Length; i++)
                {
                    if (fields[i].IsDefined(typeof(InspectorGroupAttribute), inherit: true))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Type ResolveChildHostType(SerializedProperty property)
        {
            if (property.propertyType == SerializedPropertyType.ManagedReference)
            {
                return SerializeReferenceTypeUtility.ResolveManagedReferenceDynamicType(property);
            }

            return property.boxedValue?.GetType();
        }
    }
}
