using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Assets
{
    public interface IAssetLoader : IDisposable
    {
        int LoadedCount { get; }

        UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object;
    }
}
