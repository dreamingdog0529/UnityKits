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

        ReadOnlyReactiveProperty<bool> IsSePlaying { get; }

        Observable<AudioClip> BgmPlayed { get; }

        Observable<AudioClip> SePlayed { get; }

        void SetBgmVolume(float volume);

        void SetSeVolume(float volume);

        UniTask PlayBgmAsync(string address, CancellationToken cancellation = default);

        void StopBgm();

        UniTask PlaySeAsync(string address, CancellationToken cancellation = default);
    }
}
