namespace UnityKits.Audio
{
    public interface IAudioPlaybackHandleController
    {
        bool IsAlive(int id, long generation);

        void Stop(int id, long generation);

        void SetPosition(int id, long generation, AudioPosition position);
    }
}
