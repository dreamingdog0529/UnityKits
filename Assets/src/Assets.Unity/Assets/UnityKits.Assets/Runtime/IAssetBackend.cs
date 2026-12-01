#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Assets
{
    /// <summary>読み込んだアセット1件分の所有権。破棄で実アセットを解放する</summary>
    public interface IAssetHandle : IDisposable
    {
        UnityEngine.Object Asset { get; }
    }

    /// <summary>
    /// アセットの実ロードと解放を行う差し替え点。通常は Addressables を使う実装が入り、
    /// テストではフェイクに差し替える。
    /// </summary>
    public interface IAssetBackend
    {
        UniTask<IAssetHandle> LoadAsync<T>(string address, CancellationToken cancellation)
            where T : UnityEngine.Object;
    }
}
