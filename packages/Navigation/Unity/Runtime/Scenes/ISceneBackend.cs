using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface ISceneBackend
    {
        ValueTask<ISceneHandle> LoadAsync(
            SceneSource source,
            SceneLoadRequest request,
            IProgress<float>? progress = null,
            CancellationToken cancellationToken = default
        );
    }
}
