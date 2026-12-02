#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Assets
{
    public interface IAssetHandle : IDisposable
    {
        UnityEngine.Object Asset { get; }
    }

    public interface IAssetBackend
    {
        UniTask<IAssetHandle> LoadAsync<T>(string address, CancellationToken cancellation)
            where T : UnityEngine.Object;
    }
}
