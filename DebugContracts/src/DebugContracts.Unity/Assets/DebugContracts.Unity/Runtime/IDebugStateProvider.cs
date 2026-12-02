using System.Text.Json;

namespace DebugContracts
{
    public interface IDebugStateProvider
    {
        string SectionName { get; }

        JsonElement CaptureState();
    }
}
