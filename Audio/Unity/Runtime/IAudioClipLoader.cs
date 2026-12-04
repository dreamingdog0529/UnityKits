using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudioClipLoader
    {
        UniTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default);
    }
}
