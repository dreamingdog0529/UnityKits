using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    public interface IAudioService
    {
        ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip { get; }

        ReadOnlyReactiveProperty<bool> IsBgmPlaying { get; }

        ReadOnlyReactiveProperty<bool> IsSePlaying { get; }

        Observable<AudioClip> BgmPlayed { get; }

        Observable<AudioClip> SePlayed { get; }

        IAudioChannelState GetChannel(IAudioChannel channel);

        UniTask PlayBgmAsync(IAudioChannel channel, string address, CancellationToken cancellation = default);

        void StopBgm();

        UniTask PlaySeAsync(IAudioChannel channel, string address, CancellationToken cancellation = default);
    }
}
