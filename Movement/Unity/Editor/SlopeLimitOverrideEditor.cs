using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Movement.Editor
{
    [CustomEditor(typeof(SlopeLimitOverride))]
    [CanEditMultipleObjects]
    public sealed class SlopeLimitOverrideEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            return Build(serializedObject, targets);
        }

        internal static VisualElement Build(SerializedObject serializedObject, Object[] targets)
        {
            var root = new VisualElement();
            if (serializedObject == null)
            {
                return root;
            }

            var foldout = MovementEditorUI.CreateFoldout("坂制限", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(foldout, serializedObject.FindProperty("_slopeLimitDegrees"));
            root.Add(foldout);

            var actionBox = MovementEditorUI.CreateSectionBox("操作");
            actionBox.Add(
                MovementEditorUI.CreateActionButton("既定値に戻す", editModeOnly: true, () =>
                    ResetSlopeLimit(serializedObject, targets)
                )
            );
            root.Add(actionBox);

            return root;
        }

        internal static void ResetSlopeLimit(SerializedObject serializedObject, Object[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, "Reset SlopeLimitOverride");
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] is SlopeLimitOverride slope)
                {
                    slope.SlopeLimitDegrees = SlopeLimitOverride.DefaultSlopeDegrees;
                    EditorUtility.SetDirty(slope);
                }
            }

            serializedObject?.Update();
        }
    }
}
