using UnityEditor;
using UnityEngine.UIElements;

namespace UnityKits.Inspector.Editor
{
    public abstract class InspectorEditorBase : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            return InspectorBuilder.Build(serializedObject, targets);
        }
    }
}
