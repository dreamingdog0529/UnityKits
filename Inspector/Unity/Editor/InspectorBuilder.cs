using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UIElements;
using UnityKits.Inspector;

namespace UnityKits.Inspector.Editor
{
    public static class InspectorBuilder
    {
        private const string ScriptPropertyName = "m_Script";
        private const int MaxSerializeReferenceDepth = 16;
        private const float GroupHeaderMarginBottom = 3f;
        private const string CycleOrDepthLimitMessage = "循環参照またはネスト上限のため展開を省略しました。";

        private const BindingFlags InstanceFieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private const BindingFlags ButtonMethodFlags =
            BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;

        [ThreadStatic]
        private static HashSet<long> s_activeReferenceIds;

        [ThreadStatic]
        private static int s_serializeReferenceDepth;

        public static VisualElement Build(SerializedObject serializedObject, UnityEngine.Object[] targets)
        {
            var root = new VisualElement();
            if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
            {
                return root;
            }

            var refreshCallbacks = new List<Action>();

            void RefreshAll()
            {
                if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                {
                    return;
                }

                serializedObject.UpdateIfRequiredOrScript();
                for (var i = 0; i < refreshCallbacks.Count; i++)
                {
                    refreshCallbacks[i].Invoke();
                }
            }

            using (var scriptProperty = serializedObject.FindProperty(ScriptPropertyName))
            {
                if (scriptProperty != null)
                {
                    var scriptField = new PropertyField(scriptProperty);
                    scriptField.SetEnabled(false);
                    root.Add(scriptField);
                }
            }

            var targetType = serializedObject.targetObject.GetType();
            var groupContainers = new Dictionary<string, VisualElement>(StringComparer.Ordinal);

            using (var iterator = serializedObject.GetIterator())
            {
                var enterChildren = true;
                while (iterator.NextVisible(enterChildren))
                {
                    enterChildren = false;
                    if (string.Equals(iterator.name, ScriptPropertyName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    using var propertyCopy = iterator.Copy();
                    var field = InspectorConditionEvaluator.FindFieldInHierarchy(targetType, propertyCopy.name);
                    AddPropertyElement(root, groupContainers, propertyCopy, field, refreshCallbacks);
                }
            }

            AddButtonElements(
                root,
                groupContainers,
                serializedObject,
                targets,
                targetType,
                refreshCallbacks,
                RefreshAll
            );

            RefreshAll();
            root.TrackSerializedObjectValue(serializedObject, _ => RefreshAll());
            InspectorUI.RegisterPlayModeRefresh(root, RefreshAll);
            return root;
        }

        internal static void BuildChildProperties(SerializedProperty parentProperty, VisualElement container)
        {
            if (parentProperty == null || container == null)
            {
                return;
            }

            var serializedObject = parentProperty.serializedObject;
            if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
            {
                container.Clear();
                return;
            }

            var isManagedReference = parentProperty.propertyType == SerializedPropertyType.ManagedReference;
            var referenceId = 0L;
            var trackedReferenceId = false;

            if (isManagedReference)
            {
                s_activeReferenceIds ??= new HashSet<long>();
                referenceId = parentProperty.managedReferenceId;
                var hasValidReferenceId = IsValidManagedReferenceId(referenceId);

                if (
                    s_serializeReferenceDepth >= MaxSerializeReferenceDepth
                    || (hasValidReferenceId && s_activeReferenceIds.Contains(referenceId))
                )
                {
                    container.Clear();
                    container.Add(new HelpBox(CycleOrDepthLimitMessage, HelpBoxMessageType.Warning));
                    return;
                }

                s_serializeReferenceDepth++;
                if (hasValidReferenceId)
                {
                    s_activeReferenceIds.Add(referenceId);
                    trackedReferenceId = true;
                }
            }

            try
            {
                container.Clear();
                // 毎回新しい子コンテナへトラッカーとイベントを紐付け、再構築時の蓄積を防ぐ
                var content = new VisualElement();
                container.Add(content);

                var refreshCallbacks = new List<Action>();
                var groupContainers = new Dictionary<string, VisualElement>(StringComparer.Ordinal);
                var hostType = ResolveChildHostType(parentProperty);

                using (var iterator = parentProperty.Copy())
                using (var endProperty = iterator.GetEndProperty())
                {
                    if (iterator.NextVisible(enterChildren: true))
                    {
                        while (!SerializedProperty.EqualContents(iterator, endProperty))
                        {
                            using var childCopy = iterator.Copy();
                            var field =
                                hostType != null
                                    ? InspectorConditionEvaluator.FindFieldInHierarchy(hostType, childCopy.name)
                                    : null;
                            AddPropertyElement(content, groupContainers, childCopy, field, refreshCallbacks);

                            if (!iterator.NextVisible(enterChildren: false))
                            {
                                break;
                            }
                        }
                    }
                }

                void RefreshChildren()
                {
                    if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                    {
                        return;
                    }

                    serializedObject.UpdateIfRequiredOrScript();
                    for (var i = 0; i < refreshCallbacks.Count; i++)
                    {
                        refreshCallbacks[i].Invoke();
                    }
                }

                RefreshChildren();
                if (refreshCallbacks.Count > 0)
                {
                    content.TrackSerializedObjectValue(serializedObject, _ => RefreshChildren());
                    InspectorUI.RegisterPlayModeRefresh(content, RefreshChildren);
                }

                content.Bind(serializedObject);
            }
            finally
            {
                if (isManagedReference)
                {
                    s_serializeReferenceDepth--;
                    if (trackedReferenceId)
                    {
                        s_activeReferenceIds.Remove(referenceId);
                    }
                }
            }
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
            var conditionAttrs = GetConditionalVisibilityAttributes(field);
            var parent = GetOrCreateContainer(root, groupContainers, groupAttr);

            VisualElement element;
            if (IsActiveManagedReferenceCycle(property))
            {
                element = new HelpBox(
                    $"{property.displayName}: {CycleOrDepthLimitMessage}",
                    HelpBoxMessageType.Warning
                );
            }
            else if (ShouldRenderGroupedNestedObject(property, field))
            {
                element = BuildGroupedNestedProperty(property, field.FieldType, refreshCallbacks);
            }
            else
            {
                element = new PropertyField(property);
            }

            if (readOnlyAttr != null)
            {
                refreshCallbacks.Add(() =>
                    element.SetEnabled(
                        !InspectorConditionEvaluator.IsReadOnly(readOnlyAttr, EditorApplication.isPlaying)
                    )
                );
            }

            if (conditionAttrs.Length > 0)
            {
                var serializedObject = property.serializedObject;
                var propertyPath = property.propertyPath;
                refreshCallbacks.Add(() =>
                {
                    if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                    {
                        return;
                    }

                    using var currentProp = serializedObject.FindProperty(propertyPath);
                    if (currentProp == null)
                    {
                        return;
                    }

                    var visible = InspectorConditionEvaluator.EvaluateVisibility(currentProp, conditionAttrs);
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
            var serializedObject = property.serializedObject;
            var propertyPath = property.propertyPath;
            var foldout = new Foldout { text = property.displayName, value = property.isExpanded };
            foldout.RegisterValueChangedCallback(evt =>
            {
                if (evt.target != foldout || !InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                {
                    return;
                }

                using var currentProp = serializedObject.FindProperty(propertyPath);
                if (currentProp == null)
                {
                    return;
                }

                currentProp.isExpanded = evt.newValue;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
            });

            var nestedGroups = new Dictionary<string, VisualElement>(StringComparer.Ordinal);
            using (var iterator = property.Copy())
            using (var endProperty = iterator.GetEndProperty())
            {
                if (iterator.NextVisible(enterChildren: true))
                {
                    while (!SerializedProperty.EqualContents(iterator, endProperty))
                    {
                        using var childCopy = iterator.Copy();
                        var childField = InspectorConditionEvaluator.FindFieldInHierarchy(fieldType, childCopy.name);
                        AddPropertyElement(foldout, nestedGroups, childCopy, childField, refreshCallbacks);

                        if (!iterator.NextVisible(enterChildren: false))
                        {
                            break;
                        }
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
            List<Action> refreshCallbacks,
            Action refreshAll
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
                var conditionAttrs = GetConditionalVisibilityAttributes(method);
                var parent = GetOrCreateContainer(root, groupContainers, groupAttr);

                var label = string.IsNullOrWhiteSpace(buttonAttr.Label)
                    ? ObjectNames.NicifyVariableName(method.Name)
                    : buttonAttr.Label;

                var capturedMethod = method;
                var capturedLabel = label;
                var button = new Button(() =>
                {
                    if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                    {
                        return;
                    }

                    serializedObject.ApplyModifiedProperties();
                    InspectorConditionEvaluator.InvokeButton(capturedMethod, targets, capturedLabel);
                    if (InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                    {
                        serializedObject.Update();
                        refreshAll();
                    }
                })
                {
                    text = label,
                };
                button.style.marginTop = InspectorUI.ButtonVerticalMargin;
                button.style.marginBottom = InspectorUI.ButtonVerticalMargin;

                refreshCallbacks.Add(() =>
                    button.SetEnabled(
                        InspectorConditionEvaluator.IsButtonEnabled(buttonAttr, EditorApplication.isPlaying)
                    )
                );

                if (conditionAttrs.Length > 0)
                {
                    refreshCallbacks.Add(() =>
                    {
                        var visible = InspectorConditionEvaluator.EvaluateVisibility(targets, conditionAttrs);
                        button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    });
                }

                parent.Add(button);
            }
        }

        private static List<MethodInfo> CollectButtonMethods(Type targetType)
        {
            var result = new List<MethodInfo>();
            var indexByBaseDefinition = new Dictionary<MethodInfo, int>();
            var hierarchy = new Stack<Type>();
            for (var current = targetType; current != null && current != typeof(object); current = current.BaseType)
            {
                hierarchy.Push(current);
            }

            while (hierarchy.Count > 0)
            {
                var current = hierarchy.Pop();
                var methods = current.GetMethods(ButtonMethodFlags);
                for (var i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    if (
                        method.IsGenericMethod
                        || method.ContainsGenericParameters
                        || method.GetParameters().Length != 0
                    )
                    {
                        continue;
                    }

                    if (!method.IsDefined(typeof(InspectorButtonAttribute), inherit: true))
                    {
                        continue;
                    }

                    var baseDefinition = method.GetBaseDefinition();
                    if (indexByBaseDefinition.TryGetValue(baseDefinition, out var existingIndex))
                    {
                        result[existingIndex] = method;
                    }
                    else
                    {
                        indexByBaseDefinition.Add(baseDefinition, result.Count);
                        result.Add(method);
                    }
                }
            }

            return result;
        }

        private static ConditionalVisibilityAttribute[] GetConditionalVisibilityAttributes(MemberInfo member)
        {
            if (member == null)
            {
                return Array.Empty<ConditionalVisibilityAttribute>();
            }

            List<ConditionalVisibilityAttribute> list = null;
            foreach (var attr in member.GetCustomAttributes<ConditionalVisibilityAttribute>(inherit: true))
            {
                list ??= new List<ConditionalVisibilityAttribute>();
                list.Add(attr);
            }

            return list != null ? list.ToArray() : Array.Empty<ConditionalVisibilityAttribute>();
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

            var box = InspectorUI.CreateGroupBox();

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
                header.style.marginBottom = GroupHeaderMarginBottom;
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
                var fields = current.GetFields(InstanceFieldFlags);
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

            try
            {
                return property.boxedValue?.GetType();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static bool IsValidManagedReferenceId(long referenceId)
        {
            return referenceId != ManagedReferenceUtility.RefIdNull
                && referenceId != ManagedReferenceUtility.RefIdUnknown;
        }

        private static bool IsActiveManagedReferenceCycle(SerializedProperty property)
        {
            if (
                property == null
                || property.propertyType != SerializedPropertyType.ManagedReference
                || s_activeReferenceIds == null
                || s_activeReferenceIds.Count == 0
            )
            {
                return false;
            }

            var referenceId = property.managedReferenceId;
            return IsValidManagedReferenceId(referenceId) && s_activeReferenceIds.Contains(referenceId);
        }
    }
}
