using System.Text.Json;

namespace UnityKits.Debug
{
    public interface IDebugStateProvider
    {
        string SectionName { get; }

        JsonElement CaptureState();
    }
}
