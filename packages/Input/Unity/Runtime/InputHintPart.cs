namespace UnityKits.Input
{
    public readonly record struct InputHintPart(
        string ControlPath,
        string ControlName,
        string DisplayText,
        string GlyphKey,
        string PartName,
        InputDeviceFamily DeviceFamily,
        int BindingIndex
    );
}
