using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Movement.Editor
{
    [CustomEditor(typeof(MotorAuthoring))]
    [CanEditMultipleObjects]
    public sealed class MotorAuthoringEditor : UnityEditor.Editor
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

            var shapeFoldout = MovementEditorUI.CreateFoldout("形状", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)),
                readOnlyInPlayMode: true
            );

            var radiusField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.Radius))
            );
            MovementEditorUI.BindVisibility(radiusField, serializedObject, () =>
            {
                var shape = (MotorShapeType)
                    serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex;
                return shape == MotorShapeType.Capsule || shape == MotorShapeType.Sphere;
            });

            var heightField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.StandingHeight))
            );
            MovementEditorUI.BindVisibility(heightField, serializedObject, () =>
                (MotorShapeType)serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex
                == MotorShapeType.Capsule
            );

            var boxSizeField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.BoxSize))
            );
            MovementEditorUI.BindVisibility(boxSizeField, serializedObject, () =>
                (MotorShapeType)serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex
                == MotorShapeType.Box
            );

            var boxBevelField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.BoxBevelRadius))
            );
            MovementEditorUI.BindVisibility(boxBevelField, serializedObject, () =>
                (MotorShapeType)serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex
                == MotorShapeType.Box
            );

            var crouchEnabledField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.CrouchEnabled))
            );
            MovementEditorUI.BindVisibility(crouchEnabledField, serializedObject, () =>
                (MotorShapeType)serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex
                != MotorShapeType.Sphere
            );

            var crouchHeightField = MovementEditorUI.AddPropertyField(
                shapeFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.CrouchHeight))
            );
            MovementEditorUI.BindVisibility(crouchHeightField, serializedObject, () =>
                (MotorShapeType)serializedObject.FindProperty(nameof(MotorAuthoring.ShapeType)).enumValueIndex
                    != MotorShapeType.Sphere
                && serializedObject.FindProperty(nameof(MotorAuthoring.CrouchEnabled)).boolValue
            );

            root.Add(shapeFoldout);

            var moveFoldout = MovementEditorUI.CreateFoldout("移動", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(
                moveFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.MaxSpeed))
            );
            MovementEditorUI.AddPropertyField(
                moveFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.Acceleration))
            );
            MovementEditorUI.AddPropertyField(
                moveFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.GroundFriction))
            );
            root.Add(moveFoldout);

            var physicsFoldout = MovementEditorUI.CreateFoldout("物理", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(
                physicsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.Gravity))
            );
            MovementEditorUI.AddPropertyField(
                physicsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.MaxStepHeight))
            );
            MovementEditorUI.AddPropertyField(
                physicsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.SlopeLimitDegrees))
            );
            MovementEditorUI.AddPropertyField(
                physicsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.Mass))
            );
            root.Add(physicsFoldout);

            var ecsFoldout = MovementEditorUI.CreateFoldout("ECS・群衆", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(
                ecsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.LightweightCrowdMode)),
                readOnlyInPlayMode: true
            );

            var dynamicBodyField = MovementEditorUI.AddPropertyField(
                ecsFoldout,
                serializedObject.FindProperty(nameof(MotorAuthoring.SimulateDynamicBody))
            );
            MovementEditorUI.BindVisibility(dynamicBodyField, serializedObject, () =>
                !serializedObject.FindProperty(nameof(MotorAuthoring.LightweightCrowdMode)).boolValue
            );
            root.Add(ecsFoldout);

            var actionBox = MovementEditorUI.CreateSectionBox("操作");
            actionBox.Add(
                MovementEditorUI.CreateActionButton("既定値に戻す", editModeOnly: true, () =>
                    ResetToDefaults(serializedObject, targets)
                )
            );
            root.Add(actionBox);

            return root;
        }

        internal static void ResetToDefaults(SerializedObject serializedObject, Object[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, "Reset MotorAuthoring Defaults");
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] is MotorAuthoring authoring)
                {
                    authoring.ShapeType = MotorShapeType.Capsule;
                    authoring.Radius = 0.5f;
                    authoring.StandingHeight = 2.0f;
                    authoring.CrouchHeight = 1.25f;
                    authoring.BoxSize = new Vector3(1.0f, 2.0f, 1.0f);
                    authoring.BoxBevelRadius = 0.01f;
                    authoring.CrouchEnabled = true;
                    authoring.MaxSpeed = 5f;
                    authoring.Acceleration = 20f;
                    authoring.GroundFriction = 8f;
                    authoring.Gravity = -9.81f;
                    authoring.MaxStepHeight = 0.45f;
                    authoring.SlopeLimitDegrees = 50f;
                    authoring.Mass = 1f;
                    authoring.SimulateDynamicBody = true;
                    authoring.LightweightCrowdMode = false;
                    EditorUtility.SetDirty(authoring);
                }
            }

            serializedObject?.Update();
        }
    }
}
