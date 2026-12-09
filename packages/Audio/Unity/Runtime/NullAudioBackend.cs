using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public sealed class NullAudioBackend : IAudioPlaybackBackend
    {
        public void AttachChannels(IReadOnlyList<AudioChannel> channels) { }

        public ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        ) => new(AudioPlaybackHandle.Invalid);

        public void Stop(AudioChannel channel) { }

        public void StopAll() { }

        public void OnChannelEffectiveStateChanged(AudioChannel channel) { }

        public void Dispose() { }
    }
}
