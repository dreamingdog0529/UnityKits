using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio.Unity
{
    public interface IAudioClipLoader
    {
        ValueTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default);
    }
}
