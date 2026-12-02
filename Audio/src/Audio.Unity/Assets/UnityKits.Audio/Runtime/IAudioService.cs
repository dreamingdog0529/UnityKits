#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    public interface IAudioService
    {
        ReadOnlyReactiveProperty<float> BgmVolume { get; }

        ReadOnlyReactiveProperty<float> SeVolume { get; }

        ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip { get; }

        ReadOnlyReactiveProperty<bool> IsBgmPlaying { get; }

        Observable<AudioClip> SePlayed { get; }

        void SetBgmVolume(float volume);

        void SetSeVolume(float volume);

        UniTask PlayBgmAsync(AudioClip clip, CancellationToken cancellation = default);

        UniTask PlayBgmAsync(string address, CancellationToken cancellation = default);

        void StopBgm();

        void PlaySe(AudioClip clip);

        UniTask PlaySeAsync(string address, CancellationToken cancellation = default);
    }
}
