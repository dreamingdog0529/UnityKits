using System.Text.Json;

namespace UnityKits.Debug
{
    public interface IDebugSection
    {
        string Name { get; }

        JsonElement CaptureSnapshot();
    }
}
