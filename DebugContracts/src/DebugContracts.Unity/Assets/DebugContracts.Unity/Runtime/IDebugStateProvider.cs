using System.Text.Json;

namespace UnityKits.DebugContracts
{
    public interface IDebugStateProvider
    {
        string SectionName { get; }

        JsonElement CaptureState();
    }
}
