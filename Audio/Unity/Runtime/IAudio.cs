using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudio<out TChannels>
        where TChannels : AudioChannel
    {
        TChannels Channels { get; }

        IReadOnlyList<AudioChannel> AllChannels { get; }

        bool TryFindChannel(string path, out AudioChannel? channel);

        UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default);

        void Stop(AudioChannel channel);

        void StopAll();
    }
}
