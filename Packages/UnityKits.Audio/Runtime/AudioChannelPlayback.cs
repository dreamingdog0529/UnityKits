using System;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    // チャンネルごとの再生状態。Stream チャンネルの現在の音源と再生中かどうかを持ち、再生されるたびにクリップを流す。実体はサービスが持ち、チャンネルノードはこの面をそのまま公開する
    public sealed class AudioChannelPlayback : IDisposable
    {
        private readonly ReactiveProperty<AudioClip?> _currentClip = new(null);
        private readonly ReactiveProperty<bool> _isPlaying = new(false);
        private readonly Subject<AudioClip> _played = new();

        public ReadOnlyReactiveProperty<AudioClip?> CurrentClip => _currentClip;

        public ReadOnlyReactiveProperty<bool> IsPlaying => _isPlaying;

        public Observable<AudioClip> Played => _played;

        internal Action? StopHandler { get; set; }

        public void RequestStop() => StopHandler?.Invoke();

        internal void SetCurrentClip(AudioClip? clip) => _currentClip.Value = clip;

        internal void SetPlaying(bool playing) => _isPlaying.Value = playing;

        internal void NotifyPlayed(AudioClip clip) => _played.OnNext(clip);

        public void Dispose()
        {
            _currentClip.Dispose();
            _isPlaying.Dispose();
            _played.Dispose();
        }
    }
}
