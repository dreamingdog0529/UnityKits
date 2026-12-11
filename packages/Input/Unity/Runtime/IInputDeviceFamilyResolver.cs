using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public interface IInputDeviceFamilyResolver
    {
        InputDeviceFamily Resolve(InputDevice device);
    }
}
