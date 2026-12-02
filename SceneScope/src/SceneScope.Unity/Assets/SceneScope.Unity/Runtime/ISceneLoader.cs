using System;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.SceneScope
{
    internal interface ISceneLoader
    {
        UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress);
    }
}
