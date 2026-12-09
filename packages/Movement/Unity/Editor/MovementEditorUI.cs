using System;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Movement.Editor
{
    internal static class MovementEditorUI
    {
        public static Foldout CreateFoldout(string title, bool defaultExpanded = true)
        {
            var foldout = new Foldout { text = title, value = defaultExpanded };
            foldout.style.marginTop = 4f;
            foldout.style.marginBottom = 2f;
            foldout.style.paddingLeft = 4f;
            foldout.style.paddingRight = 4f;
            foldout.style.paddingBottom = 4f;
            foldout.style.borderTopWidth = 1f;
            foldout.style.borderBottomWidth = 1f;
            foldout.style.borderLeftWidth = 1f;
            foldout.style.borderRightWidth = 1f;
            var borderColor = new Color(0f, 0f, 0f, 0.2f);
            foldout.style.borderTopColor = borderColor;
            foldout.style.borderBottomColor = borderColor;
            foldout.style.borderLeftColor = borderColor;
            foldout.style.borderRightColor = borderColor;
            foldout.style.borderTopLeftRadius = 3f;
            foldout.style.borderTopRightRadius = 3f;
            foldout.style.borderBottomLeftRadius = 3f;
            foldout.style.borderBottomRightRadius = 3f;
            return foldout;
        }

        public static VisualElement CreateSectionBox(string title)
        {
            var box = new VisualElement();
            box.style.marginTop = 4f;
            box.style.marginBottom = 2f;
            box.style.paddingTop = 4f;
            box.style.paddingBottom = 4f;
            box.style.paddingLeft = 6f;
            box.style.paddingRight = 6f;
            box.style.borderTopWidth = 1f;
            box.style.borderBottomWidth = 1f;
            box.style.borderLeftWidth = 1f;
            box.style.borderRightWidth = 1f;
            var borderColor = new Color(0f, 0f, 0f, 0.2f);
            box.style.borderTopColor = borderColor;
            box.style.borderBottomColor = borderColor;
            box.style.borderLeftColor = borderColor;
            box.style.borderRightColor = borderColor;
            box.style.borderTopLeftRadius = 3f;
            box.style.borderTopRightRadius = 3f;
            box.style.borderBottomLeftRadius = 3f;
            box.style.borderBottomRightRadius = 3f;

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
            if (property == null)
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

        public static Button CreateActionButton(string label, bool editModeOnly, Action onClick)
        {
            var button = new Button(onClick) { text = label };
            button.style.marginTop = 2f;
            button.style.marginBottom = 2f;
            if (editModeOnly)
            {
                button.SetEnabled(!EditorApplication.isPlaying);
            }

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
                selectButton.text = SerializeReferenceTypeUtility.GetDisplayLabel(currentType, candidates);

                bodyContainer.Clear();
                if (currentType == null)
                {
                    return;
                }

                var iter = currentProp.Copy();
                var end = currentProp.GetEndProperty();
                var enterChildren = true;
                while (iter.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iter, end))
                {
                    enterChildren = false;
                    var childField = new PropertyField(iter.Copy());
                    childField.Bind(serializedObject);
                    bodyContainer.Add(childField);
                }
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
    }
}
