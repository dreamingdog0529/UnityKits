using System;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Inspector.Editor
{
    public static class InspectorUI
    {
        public static VisualElement CreateGroupBox()
        {
            var box = new VisualElement();
            ApplyBoxStyle(box);
            return box;
        }

        public static Foldout CreateFoldout(string title, bool defaultExpanded = true)
        {
            var foldout = new Foldout { text = title, value = defaultExpanded };
            ApplyBoxStyle(foldout);
            return foldout;
        }

        public static VisualElement CreateSectionBox(string title)
        {
            var box = CreateGroupBox();
            var header = new Label(title);
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.style.marginBottom = 4f;
            box.Add(header);
            return box;
        }

        public static PropertyField AddPropertyField(
            VisualElement parent,
            SerializedProperty property,
            string label = null,
            bool readOnlyInPlayMode = false
        )
        {
            if (parent == null || property == null)
            {
                return null;
            }

            var field = label != null ? new PropertyField(property, label) : new PropertyField(property);
            field.BindProperty(property);
            if (readOnlyInPlayMode)
            {
                field.SetEnabled(!EditorApplication.isPlaying);
            }

            parent.Add(field);
            return field;
        }

        public static void BindVisibility(
            VisualElement element,
            SerializedObject serializedObject,
            Func<bool> isVisible
        )
        {
            if (element == null || serializedObject == null || isVisible == null)
            {
                return;
            }

            void Refresh()
            {
                serializedObject.UpdateIfRequiredOrScript();
                element.style.display = isVisible() ? DisplayStyle.Flex : DisplayStyle.None;
            }

            Refresh();
            element.TrackSerializedObjectValue(serializedObject, _ => Refresh());
        }

        public static Button CreateActionButton(string label, InspectorButtonMode mode, Action onClick)
        {
            var button = new Button(onClick) { text = label };
            button.style.marginTop = 2f;
            button.style.marginBottom = 2f;
            var enabled = mode switch
            {
                InspectorButtonMode.EditModeOnly => !EditorApplication.isPlaying,
                InspectorButtonMode.PlayModeOnly => EditorApplication.isPlaying,
                _ => true,
            };
            button.SetEnabled(enabled);
            return button;
        }

        public static VisualElement CreateSerializeReferenceElement(
            SerializedProperty property,
            string label,
            Type baseType,
            bool allowNull = true,
            bool preserveValues = true
        )
        {
            var root = new VisualElement();
            if (property == null)
            {
                return root;
            }

            root.style.flexDirection = FlexDirection.Column;
            root.style.marginTop = 2f;
            root.style.marginBottom = 2f;

            var serializedObject = property.serializedObject;
            var propertyPath = property.propertyPath;
            var headerRow = new VisualElement();
            headerRow.style.flexDirection = FlexDirection.Row;
            headerRow.style.alignItems = Align.Center;

            var titleLabel = new Label(label ?? property.displayName);
            titleLabel.style.minWidth = 100f;
            titleLabel.style.marginRight = 4f;
            headerRow.Add(titleLabel);

            var selectButton = new Button();
            selectButton.style.flexGrow = 1f;
            selectButton.style.unityTextAlign = TextAnchor.MiddleLeft;
            headerRow.Add(selectButton);
            root.Add(headerRow);

            var bodyContainer = new VisualElement();
            bodyContainer.style.paddingLeft = 12f;
            bodyContainer.style.marginTop = 2f;
            root.Add(bodyContainer);

            void Refresh()
            {
                serializedObject.UpdateIfRequiredOrScript();
                var currentProp = serializedObject.FindProperty(propertyPath);
                if (currentProp == null)
                {
                    return;
                }

                var candidates = SerializeReferenceTypeUtility.BuildCandidates(baseType, allowNull);
                var currentType = SerializeReferenceTypeUtility.ResolveManagedReferenceDynamicType(currentProp);
                var displayLabel = SerializeReferenceTypeUtility.GetDisplayLabel(currentType, candidates);
                selectButton.text = $"{displayLabel} \u25be";
                selectButton.tooltip = currentType?.FullName ?? SerializeReferenceTypeUtility.NullDisplayName;

                bodyContainer.Clear();
                if (currentType == null)
                {
                    return;
                }

                InspectorBuilder.BuildChildProperties(currentProp, bodyContainer);
            }

            selectButton.clicked += () =>
            {
                serializedObject.UpdateIfRequiredOrScript();
                var currentProp = serializedObject.FindProperty(propertyPath);
                if (currentProp == null)
                {
                    return;
                }

                var candidates = SerializeReferenceTypeUtility.BuildCandidates(baseType, allowNull);
                var dropdown = new SerializeReferenceSearchDropdown(
                    new AdvancedDropdownState(),
                    baseType != null ? baseType.Name : "Select Type",
                    candidates,
                    selectedType =>
                    {
                        serializedObject.UpdateIfRequiredOrScript();
                        var targetProp = serializedObject.FindProperty(propertyPath);
                        if (targetProp == null)
                        {
                            return;
                        }

                        if (SerializeReferenceTypeUtility.AssignType(targetProp, selectedType, preserveValues))
                        {
                            Refresh();
                        }
                    }
                );
                dropdown.Show(selectButton.worldBound);
            };

            Refresh();
            root.TrackSerializedObjectValue(serializedObject, _ => Refresh());
            return root;
        }

        internal static void ApplyBoxStyle(VisualElement element)
        {
            element.style.marginTop = 4f;
            element.style.marginBottom = 4f;
            element.style.paddingTop = 4f;
            element.style.paddingBottom = 4f;
            element.style.paddingLeft = 6f;
            element.style.paddingRight = 6f;
            element.style.borderTopWidth = 1f;
            element.style.borderBottomWidth = 1f;
            element.style.borderLeftWidth = 1f;
            element.style.borderRightWidth = 1f;
            element.style.borderTopLeftRadius = 4f;
            element.style.borderTopRightRadius = 4f;
            element.style.borderBottomLeftRadius = 4f;
            element.style.borderBottomRightRadius = 4f;

            var isPro = EditorGUIUtility.isProSkin;
            var borderColor = isPro ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0.2f);
            element.style.borderTopColor = borderColor;
            element.style.borderBottomColor = borderColor;
            element.style.borderLeftColor = borderColor;
            element.style.borderRightColor = borderColor;
            element.style.backgroundColor = isPro ? new Color(1f, 1f, 1f, 0.03f) : new Color(0f, 0f, 0f, 0.03f);
        }
    }
}
