using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Movement.Editor
{
    [CustomEditor(typeof(CharacterMotor))]
    [CanEditMultipleObjects]
    public sealed class CharacterMotorEditor : UnityEditor.Editor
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

            var settingsProp = serializedObject.FindProperty("_settings");
            if (settingsProp != null)
            {
                var settingsFoldout = MovementEditorUI.CreateFoldout("設定", defaultExpanded: true);
                BuildSettingsContent(settingsFoldout, serializedObject, settingsProp);
                root.Add(settingsFoldout);
            }

            var abilitiesProp = serializedObject.FindProperty("_initialAbilities");
            if (abilitiesProp != null)
            {
                var abilitiesFoldout = MovementEditorUI.CreateFoldout("アビリティ", defaultExpanded: false);
                BuildAbilitiesList(abilitiesFoldout, serializedObject, abilitiesProp);
                root.Add(abilitiesFoldout);
            }

            var actionBox = MovementEditorUI.CreateSectionBox("操作");
            actionBox.Add(
                MovementEditorUI.CreateActionButton("設定を検証", editModeOnly: false, () =>
                    ValidateSettings(serializedObject, targets)
                )
            );
            actionBox.Add(
                MovementEditorUI.CreateActionButton("設定を既定値に戻す", editModeOnly: true, () =>
                    ResetSettings(serializedObject, targets)
                )
            );
            root.Add(actionBox);

            return root;
        }

        internal static void ValidateSettings(SerializedObject serializedObject, Object[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, "Validate CharacterMotor Settings");
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] is CharacterMotor motor)
                {
                    motor.Settings.Validate();
                    EditorUtility.SetDirty(motor);
                }
            }

            serializedObject?.Update();
        }

        internal static void ResetSettings(SerializedObject serializedObject, Object[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            Undo.RecordObjects(targets, "Reset CharacterMotor Settings");
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i] is CharacterMotor motor)
                {
                    var defaults = new MotorSettings();
                    CopySettings(defaults, motor.Settings);
                    motor.Settings.Validate();
                    EditorUtility.SetDirty(motor);
                }
            }

            serializedObject?.Update();
        }

        private static void BuildSettingsContent(
            VisualElement parent,
            SerializedObject serializedObject,
            SerializedProperty settingsProp
        )
        {
            var bodyFoldout = MovementEditorUI.CreateFoldout("体格", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(bodyFoldout, settingsProp.FindPropertyRelative("_radius"));
            MovementEditorUI.AddPropertyField(bodyFoldout, settingsProp.FindPropertyRelative("_height"));
            parent.Add(bodyFoldout);

            var physicsFoldout = MovementEditorUI.CreateFoldout("物理", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(physicsFoldout, settingsProp.FindPropertyRelative("_gravity"));
            MovementEditorUI.AddPropertyField(physicsFoldout, settingsProp.FindPropertyRelative("_maxFallSpeed"));
            MovementEditorUI.AddPropertyField(
                physicsFoldout,
                settingsProp.FindPropertyRelative("_rotationRateDegrees")
            );
            MovementEditorUI.AddPropertyField(physicsFoldout, settingsProp.FindPropertyRelative("_slopeLimitDegrees"));
            MovementEditorUI.AddPropertyField(physicsFoldout, settingsProp.FindPropertyRelative("_mass"));
            parent.Add(physicsFoldout);

            var collisionFoldout = MovementEditorUI.CreateFoldout("衝突", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(collisionFoldout, settingsProp.FindPropertyRelative("_collisionLayers"));
            parent.Add(collisionFoldout);

            var subFoldout = MovementEditorUI.CreateFoldout("サブ設定", defaultExpanded: true);
            MovementEditorUI.AddPropertyField(subFoldout, settingsProp.FindPropertyRelative("_locomotion"));

            var jumpProp = settingsProp.FindPropertyRelative("_jump");
            if (jumpProp != null)
            {
                var jumpFoldout = MovementEditorUI.CreateFoldout("Jump", defaultExpanded: true);
                var maxJumpsProp = jumpProp.FindPropertyRelative("_maxJumps");
                MovementEditorUI.AddPropertyField(jumpFoldout, maxJumpsProp);

                var jumpDetails = new VisualElement();
                MovementEditorUI.AddPropertyField(jumpDetails, jumpProp.FindPropertyRelative("_impulse"));
                MovementEditorUI.AddPropertyField(jumpDetails, jumpProp.FindPropertyRelative("_releaseVelocityScale"));
                MovementEditorUI.AddPropertyField(jumpDetails, jumpProp.FindPropertyRelative("_coyoteTime"));
                MovementEditorUI.AddPropertyField(jumpDetails, jumpProp.FindPropertyRelative("_bufferTime"));
                MovementEditorUI.BindVisibility(jumpDetails, serializedObject, () =>
                {
                    var p = serializedObject.FindProperty("_settings._jump._maxJumps");
                    return p != null && p.intValue > 0;
                });
                jumpFoldout.Add(jumpDetails);
                subFoldout.Add(jumpFoldout);
            }

            var crouchProp = settingsProp.FindPropertyRelative("_crouch");
            if (crouchProp != null)
            {
                var crouchFoldout = MovementEditorUI.CreateFoldout("Crouch", defaultExpanded: true);
                MovementEditorUI.AddPropertyField(crouchFoldout, crouchProp.FindPropertyRelative("_enabled"));

                var crouchDetails = new VisualElement();
                MovementEditorUI.AddPropertyField(crouchDetails, crouchProp.FindPropertyRelative("_height"));
                MovementEditorUI.AddPropertyField(crouchDetails, crouchProp.FindPropertyRelative("_maxSpeed"));
                MovementEditorUI.BindVisibility(crouchDetails, serializedObject, () =>
                {
                    var p = serializedObject.FindProperty("_settings._crouch._enabled");
                    return p != null && p.boolValue;
                });
                crouchFoldout.Add(crouchDetails);
                subFoldout.Add(crouchFoldout);
            }

            MovementEditorUI.AddPropertyField(subFoldout, settingsProp.FindPropertyRelative("_grounding"));
            MovementEditorUI.AddPropertyField(subFoldout, settingsProp.FindPropertyRelative("_step"));
            MovementEditorUI.AddPropertyField(subFoldout, settingsProp.FindPropertyRelative("_platform"));
            parent.Add(subFoldout);
        }

        private static void BuildAbilitiesList(
            VisualElement parent,
            SerializedObject serializedObject,
            SerializedProperty abilitiesProp
        )
        {
            var listPath = abilitiesProp.propertyPath;
            var itemsContainer = new VisualElement();
            parent.Add(itemsContainer);

            void RebuildList()
            {
                serializedObject.UpdateIfRequiredOrScript();
                var listProp = serializedObject.FindProperty(listPath);
                itemsContainer.Clear();
                if (listProp == null)
                {
                    return;
                }

                for (var i = 0; i < listProp.arraySize; i++)
                {
                    var index = i;
                    var row = new VisualElement();
                    row.style.marginBottom = 4f;
                    row.style.paddingTop = 2f;
                    row.style.paddingBottom = 2f;

                    var elemProp = listProp.GetArrayElementAtIndex(i);
                    var refElement = MovementEditorUI.CreateSerializeReferenceElement(
                        elemProp,
                        $"Element {i}",
                        typeof(MovementAbility),
                        allowNull: true,
                        preserveValues: true
                    );

                    var removeButton = new Button(() =>
                    {
                        serializedObject.UpdateIfRequiredOrScript();
                        var p = serializedObject.FindProperty(listPath);
                        if (p != null && index < p.arraySize)
                        {
                            p.DeleteArrayElementAtIndex(index);
                            serializedObject.ApplyModifiedProperties();
                            RebuildList();
                        }
                    })
                    {
                        text = "削除",
                    };
                    removeButton.style.alignSelf = Align.FlexEnd;
                    removeButton.style.width = 56f;

                    row.Add(refElement);
                    row.Add(removeButton);
                    itemsContainer.Add(row);
                }
            }

            var addButton = new Button(() =>
            {
                serializedObject.UpdateIfRequiredOrScript();
                var p = serializedObject.FindProperty(listPath);
                if (p != null)
                {
                    p.arraySize++;
                    p.GetArrayElementAtIndex(p.arraySize - 1).managedReferenceValue = null;
                    serializedObject.ApplyModifiedProperties();
                    RebuildList();
                }
            })
            {
                text = "アビリティを追加",
            };
            addButton.style.marginTop = 4f;
            parent.Add(addButton);

            RebuildList();
        }

        private static void CopySettings(MotorSettings src, MotorSettings dst)
        {
            dst.Radius = src.Radius;
            dst.Height = src.Height;
            dst.Gravity = src.Gravity;
            dst.MaxFallSpeed = src.MaxFallSpeed;
            dst.RotationRateDegrees = src.RotationRateDegrees;
            dst.SlopeLimitDegrees = src.SlopeLimitDegrees;
            dst.Mass = src.Mass;
            dst.CollisionLayers = src.CollisionLayers;

            dst.Locomotion.MaxSpeed = src.Locomotion.MaxSpeed;
            dst.Locomotion.Acceleration = src.Locomotion.Acceleration;
            dst.Locomotion.GroundFriction = src.Locomotion.GroundFriction;
            dst.Locomotion.BrakingDeceleration = src.Locomotion.BrakingDeceleration;
            dst.Locomotion.AirControl = src.Locomotion.AirControl;
            dst.Locomotion.AirFriction = src.Locomotion.AirFriction;

            dst.Jump.MaxJumps = src.Jump.MaxJumps;
            dst.Jump.Impulse = src.Jump.Impulse;
            dst.Jump.ReleaseVelocityScale = src.Jump.ReleaseVelocityScale;
            dst.Jump.CoyoteTime = src.Jump.CoyoteTime;
            dst.Jump.BufferTime = src.Jump.BufferTime;

            dst.Crouch.Enabled = src.Crouch.Enabled;
            dst.Crouch.Height = src.Crouch.Height;
            dst.Crouch.MaxSpeed = src.Crouch.MaxSpeed;

            dst.Grounding.SnapDistance = src.Grounding.SnapDistance;
            dst.Grounding.MaxDownwardSlopeChangeDegrees = src.Grounding.MaxDownwardSlopeChangeDegrees;
            dst.Grounding.CancelGroundingWhenMovingOffLedge = src.Grounding.CancelGroundingWhenMovingOffLedge;
            dst.Grounding.PerchOffset = src.Grounding.PerchOffset;
            dst.Grounding.PerchAdditionalHeight = src.Grounding.PerchAdditionalHeight;
            dst.Grounding.UseFlatBaseForGroundCheck = src.Grounding.UseFlatBaseForGroundCheck;

            dst.Step.MaxStepHeight = src.Step.MaxStepHeight;
            dst.Step.ExtraStepCheckDistance = src.Step.ExtraStepCheckDistance;
            dst.Step.StepGroundingRadiusScale = src.Step.StepGroundingRadiusScale;

            dst.Platform.FollowMovement = src.Platform.FollowMovement;
            dst.Platform.FollowRotation = src.Platform.FollowRotation;
            dst.Platform.InheritVelocityOnLeave = src.Platform.InheritVelocityOnLeave;
        }
    }
}
