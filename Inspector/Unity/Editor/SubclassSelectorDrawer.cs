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
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            if (property == null || property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return new PropertyField(property);
            }

            var selectorAttr = attribute as SubclassSelectorAttribute;
            var allowNull = selectorAttr?.AllowNull ?? true;
            var preserveValues = selectorAttr?.PreserveValues ?? true;

            var trackedProperty = property.Copy();
            var fieldType = SerializeReferenceTypeUtility.ResolveManagedReferenceFieldType(trackedProperty);
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(fieldType, allowNull);

            var root = new VisualElement();
            var headerRow = new VisualElement();
            headerRow.style.flexDirection = FlexDirection.Row;
            headerRow.style.alignItems = Align.Center;
            headerRow.style.marginTop = 1f;
            headerRow.style.marginBottom = 1f;

            var foldout = new Foldout { text = trackedProperty.displayName, value = trackedProperty.isExpanded };
            foldout.style.flexGrow = 1f;

            var bodyContainer = new VisualElement();
            bodyContainer.style.marginLeft = 14f;

            var typeButton = new Button();
            typeButton.style.minWidth = 140f;
            typeButton.style.flexShrink = 0f;
            typeButton.style.unityTextAlign = TextAnchor.MiddleLeft;

            var lastTypename = string.Empty;
            var hasInitializedBody = false;

            void UpdateBodyVisibility()
            {
                var hasInstance = !string.IsNullOrEmpty(trackedProperty.managedReferenceFullTypename);
                bodyContainer.style.display = hasInstance && foldout.value ? DisplayStyle.Flex : DisplayStyle.None;
                var checkmark = foldout.Q(className: Foldout.checkmarkUssClassName);
                if (checkmark != null)
                {
                    checkmark.style.visibility = hasInstance ? Visibility.Visible : Visibility.Hidden;
                }
            }

            void Refresh(bool forceRebuildBody)
            {
                trackedProperty.serializedObject.UpdateIfRequiredOrScript();
                var currentTypename = trackedProperty.managedReferenceFullTypename ?? string.Empty;
                var currentType = SerializeReferenceTypeUtility.ResolveManagedReferenceDynamicType(trackedProperty);
                var label = SerializeReferenceTypeUtility.GetDisplayLabel(currentType, candidates);
                typeButton.text = $"{label} \u25be";
                typeButton.tooltip = currentType?.FullName ?? SerializeReferenceTypeUtility.NullDisplayName;

                if (
                    forceRebuildBody
                    || !hasInitializedBody
                    || !string.Equals(lastTypename, currentTypename, StringComparison.Ordinal)
                )
                {
                    lastTypename = currentTypename;
                    hasInitializedBody = true;
                    if (currentType != null)
                    {
                        InspectorBuilder.BuildChildProperties(trackedProperty, bodyContainer);
                    }
                    else
                    {
                        bodyContainer.Clear();
                    }
                }

                UpdateBodyVisibility();
            }

            foldout.RegisterValueChangedCallback(evt =>
            {
                trackedProperty.isExpanded = evt.newValue;
                UpdateBodyVisibility();
            });

            typeButton.clicked += () =>
            {
                var title = fieldType != null ? fieldType.Name : trackedProperty.displayName;
                var dropdown = new SerializeReferenceSearchDropdown(
                    new AdvancedDropdownState(),
                    title,
                    candidates,
                    selectedType =>
                    {
                        if (SerializeReferenceTypeUtility.AssignType(trackedProperty, selectedType, preserveValues))
                        {
                            foldout.value = selectedType != null;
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
            root.TrackPropertyValue(trackedProperty, _ => Refresh(forceRebuildBody: false));
            return root;
        }
    }
}
