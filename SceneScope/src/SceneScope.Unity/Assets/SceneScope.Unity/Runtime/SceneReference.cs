using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    public abstract class SceneReference
    {
        internal abstract UniTask<ILoadedScene> LoadAsync(CancellationToken cancellationToken, IProgress<float> progress);
    }
}
