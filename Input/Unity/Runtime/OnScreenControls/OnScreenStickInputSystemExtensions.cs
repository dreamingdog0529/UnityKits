namespace UnityKits.Input.OnScreenControls
{
    public static class OnScreenStickInputSystemExtensions
    {
        public static OnScreenStickInputBinding BindToInputSystem(
            this OnScreenStickElement stick,
            string controlPath = OnScreenStickInputBinding.DefaultControlPath
        )
        {
            return new OnScreenStickInputBinding(stick, controlPath);
        }
    }
}
