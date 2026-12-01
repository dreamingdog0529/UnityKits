#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Audio
{
    /// <summary>
    /// オーディオクリップをアドレスで取得する差し替え点。
    /// どの仕組みで読み込むかはこのパッケージの外の関心事で、ホストが実装を渡す。
    /// 取得はリースで返り、リースを保持している間クリップは解放されない。
    /// </summary>
    public interface IAudioAssetSource
    {
        /// <summary>アドレスでクリップを取得し、リースとして返す</summary>
        UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default);
    }

    /// <summary>
    /// 取得したクリップのリース。リースを破棄するとクリップは手放される。
    /// 破棄したリースの <see cref="Clip"/> へのアクセスは例外になる。
    /// </summary>
    public interface IAudioClipLease : IDisposable
    {
        /// <summary>リースが保持するクリップ</summary>
        AudioClip Clip { get; }
    }
}
