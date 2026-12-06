using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement.Editor
{
    [CustomPropertyDrawer(typeof(ConditionalVisibilityAttribute), useForChildren: true)]
    public sealed class ConditionalVisibilityDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var field = new PropertyField(property);
            var conditionAttr = attribute as ConditionalVisibilityAttribute;
            if (conditionAttr == null || property == null)
            {
                return field;
            }

            var trackedProperty = property.Copy();

            void UpdateVisibility()
            {
                trackedProperty.serializedObject.UpdateIfRequiredOrScript();
                var visible = InspectorConditionEvaluator.EvaluateVisibility(trackedProperty, conditionAttr);
                field.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateVisibility();
            field.TrackSerializedObjectValue(trackedProperty.serializedObject, _ => UpdateVisibility());
            return field;
        }
    }
}
