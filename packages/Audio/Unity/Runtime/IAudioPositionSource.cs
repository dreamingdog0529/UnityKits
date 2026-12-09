namespace UnityKits.Audio
{
    public interface IAudioPositionSource
    {
        bool TryGetPosition(out AudioPosition position);
    }
}
