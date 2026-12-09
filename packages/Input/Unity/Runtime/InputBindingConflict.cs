using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public readonly record struct InputBindingConflict(InputAction Action, int BindingIndex, string Path);
}
