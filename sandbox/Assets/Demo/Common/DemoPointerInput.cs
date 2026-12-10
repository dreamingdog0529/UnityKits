using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Sandbox.DemoCommon
{
    public static class DemoPointerInput
    {
        public static bool TryGetPrimaryPress(out Vector2 screenPosition)
        {
            var touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                var touches = touchscreen.touches;
                for (var i = 0; i < touches.Count; i++)
                {
                    var touch = touches[i];
                    if (touch.press.wasPressedThisFrame)
                    {
                        screenPosition = touch.position.ReadValue();
                        return true;
                    }
                }
            }

            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                screenPosition = mouse.position.ReadValue();
                return true;
            }

            screenPosition = default;
            return false;
        }
    }
}
