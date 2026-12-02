using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope
{
    public abstract class SceneReference
    {
        internal abstract UniTask<ILoadedScene> LoadAsync(CancellationToken cancellationToken, IProgress<float> progress);
    }
}
