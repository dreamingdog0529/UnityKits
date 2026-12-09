using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudio<out TChannels>
        where TChannels : AudioChannel
    {
        TChannels Channels { get; }

        IReadOnlyList<AudioChannel> AllChannels { get; }

        bool TryFindChannel(string? path, [NotNullWhen(true)] out AudioChannel? channel);

        ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        );

        AudioPlayRequest Play(AudioChannel channel, string address);

        AudioPlayRequest PlayExclusive(AudioChannel channel, string address);

        AudioPlayRequest PlayOverlapping(AudioChannel channel, string address);

        void Stop(AudioChannel channel);

        void StopAll();
    }
}
