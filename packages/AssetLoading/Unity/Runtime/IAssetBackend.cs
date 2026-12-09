using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// アセット読み込み実体の抽象バックエンド。
    /// </summary>
    public interface IAssetBackend
    {
        ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class;
    }
}
