using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Movement.Editor
{
    [CustomEditor(typeof(RootMotionDriver))]
    [CanEditMultipleObjects]
    public sealed class RootMotionDriverEditor : UnityEditor.Editor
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

            var refFoldout = MovementEditorUI.CreateFoldout("参照", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(refFoldout, serializedObject.FindProperty("_motor"));
            MovementEditorUI.AddPropertyField(refFoldout, serializedObject.FindProperty("_animator"));
            root.Add(refFoldout);

            var actionBox = MovementEditorUI.CreateSectionBox("操作");
            actionBox.Add(
                MovementEditorUI.CreateActionButton("同一オブジェクトから自動取得", editModeOnly: true, () =>
                    AutoBindComponents(serializedObject, targets)
                )
            );
            root.Add(actionBox);

            return root;
        }

        internal static void AutoBindComponents(SerializedObject serializedObject, Object[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, "Auto-Bind RootMotionDriver Components");
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] is RootMotionDriver driver && driver.gameObject != null)
                {
#pragma warning disable UNT0039
                    if (driver.Motor == null)
                    {
                        driver.Motor = driver.gameObject.GetComponent<CharacterMotor>();
                    }

                    if (driver.Animator == null)
                    {
                        driver.Animator = driver.gameObject.GetComponent<Animator>();
                    }
#pragma warning restore UNT0039
                    EditorUtility.SetDirty(driver);
                }
            }

            serializedObject?.Update();
        }
    }
}
