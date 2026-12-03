using System;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    // チャンネルノードの再生面。Stream チャンネルの現在の音源と再生中と再生イベントはサービスではなくこの面で読む
    public abstract partial class AudioChannelNode
    {
        private AudioChannelPlayback _playback = null!;

        public AudioChannelPlayback Playback => _playback ?? throw new InvalidOperationException($"チャンネル {Path} は Audio へ結び付いていません");

        public ReadOnlyReactiveProperty<AudioClip?> CurrentClip => Playback.CurrentClip;

        public ReadOnlyReactiveProperty<bool> IsPlaying => Playback.IsPlaying;

        public Observable<AudioClip> Played => Playback.Played;

        // このチャンネルの Stream 再生を止める
        public void Stop() => Playback.RequestStop();

        internal void BindPlayback(AudioChannelPlayback playback) => _playback = playback;
    }
}
