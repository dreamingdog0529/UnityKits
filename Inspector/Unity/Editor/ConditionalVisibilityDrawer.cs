using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityKits.Inspector;

namespace UnityKits.Inspector.Editor
{
    [CustomPropertyDrawer(typeof(ConditionalVisibilityAttribute), useForChildren: true)]
    public sealed class ConditionalVisibilityDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            return CreatePropertyGUI(property, attribute as ConditionalVisibilityAttribute);
        }

        internal static VisualElement CreatePropertyGUI(
            SerializedProperty property,
            ConditionalVisibilityAttribute conditionAttr
        )
        {
            var field = new PropertyField(property);
            if (conditionAttr == null || property == null)
            {
                return field;
            }

            var serializedObject = property.serializedObject;
            var propertyPath = property.propertyPath;
            if (!InspectorConditionEvaluator.IsSerializedObjectAlive(serializedObject))
            {
                return field;
            }

            void UpdateVisibility()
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

                var visible = InspectorConditionEvaluator.EvaluateVisibility(currentProp, conditionAttr);
                field.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateVisibility();
            field.TrackSerializedObjectValue(serializedObject, _ => UpdateVisibility());
            return field;
        }
    }
}
