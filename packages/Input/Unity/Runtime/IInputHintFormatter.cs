using System.Collections.Generic;

namespace UnityKits.Input
{
    public interface IInputHintFormatter
    {
        string FormatGlyphKey(
            InputDeviceFamily deviceFamily,
            string? deviceLayoutName,
            string controlPath,
            string controlName
        );

        string FormatPartDisplayText(
            string rawDisplayText,
            InputDeviceFamily deviceFamily,
            string controlPath,
            string controlName
        );

        string FormatCompositeDisplayText(InputHintKind kind, IReadOnlyList<InputHintPart> parts);
    }
}
