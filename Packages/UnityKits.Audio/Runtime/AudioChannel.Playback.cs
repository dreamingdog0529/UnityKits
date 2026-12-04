using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    public abstract partial class AudioChannel
    {
        private readonly ReactiveProperty<AudioClip?> _currentClip = new(null);
        private readonly ReactiveProperty<bool> _isPlaying = new(false);
        private readonly Subject<AudioClip> _played = new();
        private AudioEngine? _engine;

        public ReadOnlyReactiveProperty<AudioClip?> CurrentClip => _currentClip;

        public ReadOnlyReactiveProperty<bool> IsPlaying => _isPlaying;

        public Observable<AudioClip> Played => _played;

        public void Stop() => _engine?.Stop(this);

        internal void AttachPlayback(AudioEngine engine) => _engine = engine;

        internal void DetachPlayback() => _engine = null;

        internal void SetCurrentClip(AudioClip? clip)
        {
            if (_disposed)
            {
                return;
            }

            _currentClip.Value = clip;
        }

        internal void SetPlaying(bool isPlaying)
        {
            if (_disposed)
            {
                return;
            }

            _isPlaying.Value = isPlaying;
        }

        internal void NotifyPlayed(AudioClip clip)
        {
            if (_disposed)
            {
                return;
            }

            _played.OnNext(clip);
        }

        partial void OnEffectiveVolumeChanged() => _engine?.OnChannelEffectiveVolumeChanged(this);

        partial void DisposePlayback()
        {
            _engine = null;
            _currentClip.Dispose();
            _isPlaying.Dispose();
            _played.Dispose();
        }
    }
}
