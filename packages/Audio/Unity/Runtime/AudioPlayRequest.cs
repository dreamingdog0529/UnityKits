using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public readonly struct AudioPlayRequest
    {
        private readonly Func<AudioDefinition, CancellationToken, ValueTask> _executor;
        private readonly AudioChannel _channel;
        private readonly string _address;
        private readonly AudioPlaybackMode _mode;
        private readonly float _volume;
        private readonly float _pitch;
        private readonly bool _loop;
        private readonly TimeSpan _fadeIn;
        private readonly TimeSpan _fadeOut;

        internal AudioPlayRequest(
            Func<AudioDefinition, CancellationToken, ValueTask> executor,
            AudioChannel channel,
            string address,
            AudioPlaybackMode mode,
            float volume = AudioDefinition.DefaultVolume,
            float pitch = AudioDefinition.DefaultPitch,
            bool loop = false,
            TimeSpan fadeIn = default,
            TimeSpan fadeOut = default
        )
        {
            _executor = executor ?? throw new ArgumentNullException(nameof(executor));
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
            }

            _address = address;
            _mode = mode;
            _volume = volume;
            _pitch = pitch;
            _loop = loop;
            _fadeIn = fadeIn;
            _fadeOut = fadeOut;
        }

        public AudioPlayRequest Exclusive() => WithMode(AudioPlaybackMode.Exclusive);

        public AudioPlayRequest Overlapping() => WithMode(AudioPlaybackMode.Overlapping);

        public AudioPlayRequest WithMode(AudioPlaybackMode mode)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, mode, _volume, _pitch, _loop, _fadeIn, _fadeOut);
        }

        public AudioPlayRequest WithVolume(float volume)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, volume, _pitch, _loop, _fadeIn, _fadeOut);
        }

        public AudioPlayRequest WithPitch(float pitch)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, _volume, pitch, _loop, _fadeIn, _fadeOut);
        }

        public AudioPlayRequest Loop(bool loop = true)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, _volume, _pitch, loop, _fadeIn, _fadeOut);
        }

        public AudioPlayRequest WithFadeIn(TimeSpan fadeIn)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, _volume, _pitch, _loop, fadeIn, _fadeOut);
        }

        public AudioPlayRequest WithFadeIn(float seconds)
        {
            EnsureInitialized();
            return WithFadeIn(AudioDefinition.SecondsToTimeSpan(seconds, nameof(seconds)));
        }

        public AudioPlayRequest WithFadeOut(TimeSpan fadeOut)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, _volume, _pitch, _loop, _fadeIn, fadeOut);
        }

        public AudioPlayRequest WithFadeOut(float seconds)
        {
            EnsureInitialized();
            return WithFadeOut(AudioDefinition.SecondsToTimeSpan(seconds, nameof(seconds)));
        }

        public AudioPlayRequest WithFade(TimeSpan fadeIn, TimeSpan fadeOut)
        {
            EnsureInitialized();
            return new(_executor, _channel, _address, _mode, _volume, _pitch, _loop, fadeIn, fadeOut);
        }

        public AudioPlayRequest WithFade(float fadeInSeconds, float fadeOutSeconds)
        {
            EnsureInitialized();
            return WithFade(
                AudioDefinition.SecondsToTimeSpan(fadeInSeconds, nameof(fadeInSeconds)),
                AudioDefinition.SecondsToTimeSpan(fadeOutSeconds, nameof(fadeOutSeconds))
            );
        }

        public AudioDefinition ToDefinition()
        {
            EnsureInitialized();
            return new AudioDefinition(_channel, _address, _mode, _volume, _loop, _fadeIn, _fadeOut, _pitch);
        }

        public ValueTask StartAsync(CancellationToken cancellationToken = default)
        {
            var definition = ToDefinition();
            return _executor(definition, cancellationToken);
        }

        private void EnsureInitialized()
        {
            if (_executor is null)
            {
                throw new InvalidOperationException("AudioPlayRequest was not initialized.");
            }
        }
    }
}
