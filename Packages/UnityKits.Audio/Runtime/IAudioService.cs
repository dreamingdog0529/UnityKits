using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudioService
    {
        IAudioChannelState GetChannel(IAudioChannel channel);

        AudioChannelPlayback GetPlayback(IAudioChannel channel);

        UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellation = default);

        void Stop(IAudioChannel channel);
    }
}
