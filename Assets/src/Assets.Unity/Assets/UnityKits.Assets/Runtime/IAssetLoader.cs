#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Assets
{
    public interface IAssetLoader : IDisposable
    {
        int LoadedCount { get; }

        UniTask<T> LoadAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object;

        UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object;

        bool Release<T>(string address)
            where T : UnityEngine.Object;

        void ReleaseAll();
    }

    public interface ISceneAssetLoader : IAssetLoader { }

    public interface ISharedAssetLoader : IAssetLoader { }
}
