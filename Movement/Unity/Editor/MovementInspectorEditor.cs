using UnityEditor;
using UnityEngine.UIElements;
using UnityKits.Movement.Core;

namespace UnityKits.Movement.Editor
{
    public abstract class MovementInspectorEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            return MovementInspectorBuilder.Build(serializedObject, targets);
        }
    }

    [CustomEditor(typeof(CharacterMotor))]
    [CanEditMultipleObjects]
    internal sealed class CharacterMotorEditor : MovementInspectorEditor { }

    [CustomEditor(typeof(MotorAuthoring))]
    [CanEditMultipleObjects]
    internal sealed class MotorAuthoringEditor : MovementInspectorEditor { }

    [CustomEditor(typeof(SlopeLimitOverride))]
    [CanEditMultipleObjects]
    internal sealed class SlopeLimitOverrideEditor : MovementInspectorEditor { }

    [CustomEditor(typeof(RootMotionDriver))]
    [CanEditMultipleObjects]
    internal sealed class RootMotionDriverEditor : MovementInspectorEditor { }
}
