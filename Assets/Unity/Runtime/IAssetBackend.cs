using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Assets
{
    public interface IAssetBackend
    {
        UniTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object;
    }
}
