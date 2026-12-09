using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public interface IAudioPlaybackBackend : IDisposable
    {
        void AttachChannels(IReadOnlyList<AudioChannel> channels);

        ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        );

        void Stop(AudioChannel channel);

        void StopAll();

        void OnChannelEffectiveStateChanged(AudioChannel channel);
    }
}
