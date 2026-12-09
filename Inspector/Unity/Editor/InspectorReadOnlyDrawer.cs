using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityKits.Inspector;

namespace UnityKits.Inspector.Editor
{
    [CustomPropertyDrawer(typeof(InspectorReadOnlyAttribute))]
    public sealed class InspectorReadOnlyDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            return CreatePropertyGUI(property, attribute as InspectorReadOnlyAttribute);
        }

        internal static VisualElement CreatePropertyGUI(
            SerializedProperty property,
            InspectorReadOnlyAttribute readOnlyAttr
        )
        {
            var field = new PropertyField(property);

            void UpdateEnabled() =>
                field.SetEnabled(!InspectorConditionEvaluator.IsReadOnly(readOnlyAttr, EditorApplication.isPlaying));

            UpdateEnabled();
            if (readOnlyAttr != null && readOnlyAttr.PlayModeOnly)
            {
                InspectorUI.RegisterPlayModeRefresh(field, UpdateEnabled);
            }

            return field;
        }
    }
}
