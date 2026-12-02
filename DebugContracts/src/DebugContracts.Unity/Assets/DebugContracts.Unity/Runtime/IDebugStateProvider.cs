#nullable enable

namespace DebugContracts
{
    public interface IDebugStateProvider
    {
        string SectionName { get; }

        object CaptureState();
    }
}
