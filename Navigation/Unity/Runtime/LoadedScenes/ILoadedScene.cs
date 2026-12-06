using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    internal interface ILoadedScene
    {
        SceneHandler? Handler { get; }

        IScreenNavigator? ScreenNavigator { get; }

        IReadOnlyList<IUniTaskAsyncDisposable> AsyncCleanups { get; }

        void Activate();

        UniTask UnloadAsync();
    }

    internal interface ILoadedSceneLoader
    {
        UniTask<ILoadedScene> LoadAsync(SceneSource scene, IInstaller paramInstaller, IProgress<float> progress);
    }
}
