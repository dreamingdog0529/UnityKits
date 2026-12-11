using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal sealed class ActionState
    {
        internal ActionState(InputAction action, MapState mapState)
        {
            Action = action;
            MapState = mapState;
        }

        internal InputAction Action { get; }

        internal MapState MapState { get; }

        internal InputService Service => MapState.Service;

        internal InputAdjustmentRole Role { get; set; } = InputAdjustmentRole.None;

        internal bool HasExplicitRole { get; set; }

        internal ButtonActivationMode ButtonMode { get; set; } = ButtonActivationMode.Hold;

        internal bool ToggleActive { get; set; }

        internal bool PreviousLogicalPressed { get; set; }

        internal bool TriggerPressed { get; set; }

        internal uint TriggerPressedAtStep { get; set; }

        internal uint TriggerReleasedAtStep { get; set; }

        internal float OuterBoostElapsedSeconds { get; set; }

        internal float OuterBoostFactor { get; set; }

        internal double LastStepTime { get; set; } = double.NaN;

        internal void ResetToggle()
        {
            ToggleActive = false;
        }

        internal void ResetTransientState()
        {
            ToggleActive = false;
            PreviousLogicalPressed = false;
            TriggerPressed = false;
            TriggerPressedAtStep = 0;
            TriggerReleasedAtStep = 0;
            OuterBoostElapsedSeconds = 0f;
            OuterBoostFactor = 0f;
            LastStepTime = double.NaN;
        }
    }
}
