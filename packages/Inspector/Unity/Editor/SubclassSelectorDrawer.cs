using System;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Inspector;

namespace UnityKits.Inspector.Editor
{
    [CustomPropertyDrawer(typeof(SubclassSelectorAttribute))]
    public sealed class SubclassSelectorDrawer : PropertyDrawer
    {
        private const float HeaderRowMarginVertical = 1f;
        private const float BodyMarginLeft = 14f;
        private const float TypeButtonMinWidth = 140f;

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            return CreatePropertyGUI(property, attribute as SubclassSelectorAttribute);
        }

        internal static VisualElement CreatePropertyGUI(
            SerializedProperty property,
            SubclassSelectorAttribute selectorAttr
        )
        {
            if (property == null || property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return new PropertyField(property);
            }

            var serializedObject = property.serializedObject;
            if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
            {
                return new PropertyField(property);
            }

            var propertyPath = property.propertyPath;
            var allowNull = selectorAttr?.AllowNull ?? true;
            var preserveValues = selectorAttr?.PreserveValues ?? true;

            var fieldType = SerializeReferenceTypeUtility.ResolveManagedReferenceFieldType(property);
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(fieldType, allowNull);

            var root = new VisualElement();
            var headerRow = new VisualElement();
            headerRow.style.flexDirection = FlexDirection.Row;
            headerRow.style.alignItems = Align.Center;
            headerRow.style.marginTop = HeaderRowMarginVertical;
            headerRow.style.marginBottom = HeaderRowMarginVertical;

            var foldout = new Foldout { text = property.displayName, value = property.isExpanded };
            foldout.style.flexGrow = 1f;

            var bodyContainer = new VisualElement();
            bodyContainer.style.marginLeft = BodyMarginLeft;

            var typeButton = new Button();
            typeButton.style.minWidth = TypeButtonMinWidth;
            typeButton.style.flexShrink = 0f;
            typeButton.style.unityTextAlign = TextAnchor.MiddleLeft;

            VisualElement cachedCheckmark = null;
            var lastTypename = string.Empty;
            var lastMixed = false;
            var hasInitialized = false;
            var hasInstance = false;
            var isBodyBuilt = false;

            void UpdateBodyVisibility(bool showBody, bool showCheckmark)
            {
                bodyContainer.style.display = showBody ? DisplayStyle.Flex : DisplayStyle.None;
                cachedCheckmark ??= foldout.Q(className: Foldout.checkmarkUssClassName);
                if (cachedCheckmark != null)
                {
                    cachedCheckmark.style.visibility = showCheckmark ? Visibility.Visible : Visibility.Hidden;
                }
            }

            void EnsureBodyBuilt(SerializedProperty currentProp)
            {
                if (isBodyBuilt || !hasInstance || !foldout.value)
                {
                    return;
                }

                InspectorBuilder.BuildChildProperties(currentProp, bodyContainer);
                isBodyBuilt = true;
            }

            void Refresh(bool forceRebuildBody)
            {
                if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                {
                    return;
                }

                serializedObject.UpdateIfRequiredOrScript();
                using var currentProp = serializedObject.FindProperty(propertyPath);
                if (currentProp == null)
                {
                    return;
                }

                if (currentProp.hasMultipleDifferentValues)
                {
                    if (forceRebuildBody || !hasInitialized || !lastMixed)
                    {
                        typeButton.text =
                            $"{SerializeReferenceTypeUtility.MixedValuesDisplayName}{InspectorUI.DropdownArrowSuffix}";
                        typeButton.tooltip = SerializeReferenceTypeUtility.MixedValuesDisplayName;
                        lastTypename = string.Empty;
                        lastMixed = true;
                        hasInitialized = true;
                        hasInstance = false;
                        isBodyBuilt = false;
                        bodyContainer.Clear();
                    }

                    UpdateBodyVisibility(showBody: false, showCheckmark: false);
                    return;
                }

                var currentTypename = currentProp.managedReferenceFullTypename ?? string.Empty;
                var typeChanged =
                    forceRebuildBody
                    || !hasInitialized
                    || lastMixed
                    || !string.Equals(lastTypename, currentTypename, StringComparison.Ordinal);

                if (typeChanged)
                {
                    lastTypename = currentTypename;
                    lastMixed = false;
                    hasInitialized = true;
                    hasInstance = !string.IsNullOrEmpty(currentTypename);
                    isBodyBuilt = false;

                    var currentType = hasInstance
                        ? SerializeReferenceTypeUtility.ResolveManagedReferenceDynamicType(currentProp)
                        : null;
                    var label = SerializeReferenceTypeUtility.GetDisplayLabel(currentType, candidates);
                    typeButton.text = $"{label}{InspectorUI.DropdownArrowSuffix}";
                    typeButton.tooltip = currentType?.FullName ?? SerializeReferenceTypeUtility.NullDisplayName;

                    if (hasInstance && foldout.value)
                    {
                        EnsureBodyBuilt(currentProp);
                    }
                    else
                    {
                        bodyContainer.Clear();
                    }
                }

                UpdateBodyVisibility(showBody: hasInstance && foldout.value, showCheckmark: hasInstance);
            }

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

                if (evt.newValue && !lastMixed && hasInstance && !isBodyBuilt)
                {
                    EnsureBodyBuilt(currentProp);
                }

                var showCheckmark = !lastMixed && hasInstance;
                UpdateBodyVisibility(showBody: showCheckmark && evt.newValue, showCheckmark: showCheckmark);
            });

            typeButton.clicked += () =>
            {
                if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                {
                    return;
                }

                serializedObject.UpdateIfRequiredOrScript();
                using var currentProp = serializedObject.FindProperty(propertyPath);
                if (currentProp == null)
                {
                    return;
                }

                var title = fieldType != null ? fieldType.Name : currentProp.displayName;
                var dropdown = new SerializeReferenceSearchDropdown(
                    new AdvancedDropdownState(),
                    title,
                    candidates,
                    selectedType =>
                    {
                        if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                        {
                            return;
                        }

                        serializedObject.UpdateIfRequiredOrScript();
                        using var targetProp = serializedObject.FindProperty(propertyPath);
                        if (targetProp == null)
                        {
                            return;
                        }

                        if (SerializeReferenceTypeUtility.AssignType(targetProp, selectedType, preserveValues))
                        {
                            foldout.SetValueWithoutNotify(selectedType != null);
                            Refresh(forceRebuildBody: true);
                        }
                    }
                );
                dropdown.Show(typeButton.worldBound);
            };

            headerRow.Add(foldout);
            headerRow.Add(typeButton);
            root.Add(headerRow);
            root.Add(bodyContainer);

            Refresh(forceRebuildBody: true);
            root.TrackPropertyValue(property, _ => Refresh(forceRebuildBody: false));
            return root;
        }
    }
}
