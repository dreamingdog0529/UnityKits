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
            var field = new PropertyField(property);
            var readOnlyAttr = attribute as InspectorReadOnlyAttribute;
            field.SetEnabled(!InspectorConditionEvaluator.IsReadOnly(readOnlyAttr, EditorApplication.isPlaying));
            return field;
        }
    }
}
