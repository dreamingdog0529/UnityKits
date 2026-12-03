using System.Text.Json;

namespace UnityKits.Debug
{
    public interface IDebugSectionProvider
    {
        string SectionName { get; }

        JsonElement CaptureSnapshot();
    }
}
