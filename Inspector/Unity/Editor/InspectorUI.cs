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
        internal const string DropdownArrowSuffix = " \u25be";
        internal const string DefaultTypePickerTitle = "Select Type";
        internal const float ButtonVerticalMargin = 2f;

        private const float SectionHeaderMarginBottom = 4f;
        private const float SerializeReferenceVerticalMargin = 2f;
        private const float SerializeReferenceLabelMinWidth = 100f;
        private const float SerializeReferenceLabelMarginRight = 4f;
        private const float SerializeReferenceBodyPaddingLeft = 12f;
        private const float SerializeReferenceBodyMarginTop = 2f;
        private const float BoxMarginVertical = 4f;
        private const float BoxPaddingVertical = 4f;
        private const float BoxPaddingHorizontal = 6f;
        private const float BoxBorderWidth = 1f;
        private const float BoxBorderRadius = 4f;
        private const float ProSkinBorderAlpha = 0.12f;
        private const float LightSkinBorderAlpha = 0.2f;
        private const float BoxBackgroundAlpha = 0.03f;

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
            header.style.marginBottom = SectionHeaderMarginBottom;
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
                void UpdateEnabled() => field.SetEnabled(!EditorApplication.isPlaying);

                UpdateEnabled();
                RegisterPlayModeRefresh(field, UpdateEnabled);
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
                if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
                {
                    return;
                }

                serializedObject.UpdateIfRequiredOrScript();
                element.style.display = isVisible() ? DisplayStyle.Flex : DisplayStyle.None;
            }

            Refresh();
            element.TrackSerializedObjectValue(serializedObject, _ => Refresh());
        }

        public static Button CreateActionButton(string label, InspectorButtonMode mode, Action onClick)
        {
            var button = new Button(onClick) { text = label };
            button.style.marginTop = ButtonVerticalMargin;
            button.style.marginBottom = ButtonVerticalMargin;

            void UpdateEnabled() => button.SetEnabled(IsButtonModeEnabled(mode, EditorApplication.isPlaying));

            UpdateEnabled();
            if (mode != InspectorButtonMode.Always)
            {
                RegisterPlayModeRefresh(button, UpdateEnabled);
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
            if (property == null || !InspectorConditionEvaluator.IsSerializedObjectAlive(property.serializedObject))
            {
                return root;
            }

            root.style.flexDirection = FlexDirection.Column;
            root.style.marginTop = SerializeReferenceVerticalMargin;
            root.style.marginBottom = SerializeReferenceVerticalMargin;

            var serializedObject = property.serializedObject;
            var propertyPath = property.propertyPath;
            var resolvedBaseType = baseType ?? SerializeReferenceTypeUtility.ResolveManagedReferenceFieldType(property);
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(resolvedBaseType, allowNull);

            var headerRow = new VisualElement();
            headerRow.style.flexDirection = FlexDirection.Row;
            headerRow.style.alignItems = Align.Center;

            var titleLabel = new Label(label ?? property.displayName);
            titleLabel.style.minWidth = SerializeReferenceLabelMinWidth;
            titleLabel.style.marginRight = SerializeReferenceLabelMarginRight;
            headerRow.Add(titleLabel);

            var selectButton = new Button();
            selectButton.style.flexGrow = 1f;
            selectButton.style.unityTextAlign = TextAnchor.MiddleLeft;
            headerRow.Add(selectButton);
            root.Add(headerRow);

            var bodyContainer = new VisualElement();
            bodyContainer.style.paddingLeft = SerializeReferenceBodyPaddingLeft;
            bodyContainer.style.marginTop = SerializeReferenceBodyMarginTop;
            root.Add(bodyContainer);

            var lastTypename = string.Empty;
            var lastMixed = false;
            var hasInitializedBody = false;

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
                    selectButton.text = $"{SerializeReferenceTypeUtility.MixedValuesDisplayName}{DropdownArrowSuffix}";
                    selectButton.tooltip = SerializeReferenceTypeUtility.MixedValuesDisplayName;
                    if (forceRebuildBody || !hasInitializedBody || !lastMixed)
                    {
                        lastTypename = string.Empty;
                        lastMixed = true;
                        hasInitializedBody = true;
                        bodyContainer.Clear();
                    }

                    return;
                }

                var currentTypename = currentProp.managedReferenceFullTypename ?? string.Empty;
                var shouldRebuild =
                    forceRebuildBody
                    || !hasInitializedBody
                    || lastMixed
                    || !string.Equals(lastTypename, currentTypename, StringComparison.Ordinal);

                if (!shouldRebuild)
                {
                    return;
                }

                var currentType = SerializeReferenceTypeUtility.ResolveManagedReferenceDynamicType(currentProp);
                var displayLabel = SerializeReferenceTypeUtility.GetDisplayLabel(currentType, candidates);
                selectButton.text = $"{displayLabel}{DropdownArrowSuffix}";
                selectButton.tooltip = currentType?.FullName ?? SerializeReferenceTypeUtility.NullDisplayName;

                lastTypename = currentTypename;
                lastMixed = false;
                hasInitializedBody = true;

                if (currentType == null)
                {
                    bodyContainer.Clear();
                    return;
                }

                InspectorBuilder.BuildChildProperties(currentProp, bodyContainer);
            }

            selectButton.clicked += () =>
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

                var dropdown = new SerializeReferenceSearchDropdown(
                    new AdvancedDropdownState(),
                    resolvedBaseType != null ? resolvedBaseType.Name : DefaultTypePickerTitle,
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
                            Refresh(forceRebuildBody: true);
                        }
                    }
                );
                dropdown.Show(selectButton.worldBound);
            };

            Refresh(forceRebuildBody: true);
            root.TrackSerializedObjectValue(serializedObject, _ => Refresh(forceRebuildBody: false));
            return root;
        }

        internal static void RegisterPlayModeRefresh(VisualElement element, Action onPlayModeChanged)
        {
            if (element == null || onPlayModeChanged == null)
            {
                return;
            }

            var isSubscribed = false;

            void OnPlayModeStateChanged(PlayModeStateChange _)
            {
                if (element.panel == null)
                {
                    Unsubscribe();
                    return;
                }

                onPlayModeChanged();
            }

            void Subscribe()
            {
                if (isSubscribed)
                {
                    return;
                }

                isSubscribed = true;
                EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            }

            void Unsubscribe()
            {
                if (!isSubscribed)
                {
                    return;
                }

                isSubscribed = false;
                EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            }

            element.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                Subscribe();
                onPlayModeChanged();
            });
            element.RegisterCallback<DetachFromPanelEvent>(_ => Unsubscribe());

            if (element.panel != null)
            {
                Subscribe();
            }
        }

        internal static void ApplyBoxStyle(VisualElement element)
        {
            element.style.marginTop = BoxMarginVertical;
            element.style.marginBottom = BoxMarginVertical;
            element.style.paddingTop = BoxPaddingVertical;
            element.style.paddingBottom = BoxPaddingVertical;
            element.style.paddingLeft = BoxPaddingHorizontal;
            element.style.paddingRight = BoxPaddingHorizontal;
            element.style.borderTopWidth = BoxBorderWidth;
            element.style.borderBottomWidth = BoxBorderWidth;
            element.style.borderLeftWidth = BoxBorderWidth;
            element.style.borderRightWidth = BoxBorderWidth;
            element.style.borderTopLeftRadius = BoxBorderRadius;
            element.style.borderTopRightRadius = BoxBorderRadius;
            element.style.borderBottomLeftRadius = BoxBorderRadius;
            element.style.borderBottomRightRadius = BoxBorderRadius;

            var isPro = EditorGUIUtility.isProSkin;
            var borderColor = isPro
                ? new Color(1f, 1f, 1f, ProSkinBorderAlpha)
                : new Color(0f, 0f, 0f, LightSkinBorderAlpha);
            element.style.borderTopColor = borderColor;
            element.style.borderBottomColor = borderColor;
            element.style.borderLeftColor = borderColor;
            element.style.borderRightColor = borderColor;
            element.style.backgroundColor = isPro
                ? new Color(1f, 1f, 1f, BoxBackgroundAlpha)
                : new Color(0f, 0f, 0f, BoxBackgroundAlpha);
        }

        private static bool IsButtonModeEnabled(InspectorButtonMode mode, bool isPlaying)
        {
            return mode switch
            {
                InspectorButtonMode.EditModeOnly => !isPlaying,
                InspectorButtonMode.PlayModeOnly => isPlaying,
                _ => true,
            };
        }
    }
}
