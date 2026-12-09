using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudioResourceLoader
    {
        ValueTask<AudioResourceLease> LoadAsync(string address, CancellationToken cancellationToken = default);
    }
}
