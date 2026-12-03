using R3;

namespace UnityKits.Audio
{
    public interface IAudioChannelState
    {
        IAudioChannel Parent { get; }

        ReadOnlyReactiveProperty<float> Volume { get; }

        ReadOnlyReactiveProperty<float> EffectiveVolume { get; }

        ReadOnlyReactiveProperty<bool> IsMuted { get; }

        ReadOnlyReactiveProperty<bool> IsEffectivelyMuted { get; }

        void SetVolume(float volume);

        void SetMuted(bool muted);
    }
}
