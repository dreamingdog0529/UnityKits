#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    /// <summary>
    /// 音まわり（BGM／SE）の再生と音量を担うサービス。
    /// 音量と再生状態は R3 のストリームで流すため、設定データとの接続や UI の反映は購読で行う。
    /// クリップは直接渡す形と、アドレスで引く形の両方を使える。
    /// </summary>
    public interface IAudioService
    {
        ReadOnlyReactiveProperty<float> BgmVolume { get; }

        ReadOnlyReactiveProperty<float> SeVolume { get; }

        /// <summary>再生中の BGM クリップを流す。停止中は null</summary>
        ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip { get; }

        ReadOnlyReactiveProperty<bool> IsBgmPlaying { get; }

        /// <summary>SE の再生リクエストが通るたびに、そのクリップを流す</summary>
        Observable<AudioClip> SePlayed { get; }

        /// <summary>BGM 音量を設定する（0〜1 に丸める）。再生中の BGM に即時反映される</summary>
        void SetBgmVolume(float volume);

        /// <summary>SE 音量を設定する（0〜1 に丸める）。再生中の SE にも即時反映される</summary>
        void SetSeVolume(float volume);

        /// <summary>BGM を再生する。再生中の BGM は差し替わる</summary>
        UniTask PlayBgmAsync(AudioClip clip, CancellationToken cancellation = default);

        /// <summary>アドレスでクリップを読み込み、BGM として再生する。再生中と同じアドレスを指定した場合は、再読み込みも再スタートもせず再生を継続する</summary>
        UniTask PlayBgmAsync(string address, CancellationToken cancellation = default);

        void StopBgm();

        /// <summary>SE を再生する。同時再生はプールされたソースで捌く</summary>
        void PlaySe(AudioClip clip);

        /// <summary>アドレスでクリップを読み込み、SE として再生する。読み込んだクリップは使い回す</summary>
        UniTask PlaySeAsync(string address, CancellationToken cancellation = default);
    }
}
