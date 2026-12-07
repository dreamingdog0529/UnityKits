using System;

namespace UnityKits.Audio
{
    public sealed class AudioDefinition : IEquatable<AudioDefinition>
    {
        private const float MinVolume = 0f;
        private const float MaxVolume = 1f;
        private const float DefaultVolume = 1f;
        private const float DefaultPitch = 1f;

        public AudioDefinition(
            AudioChannel channel,
            string address,
            AudioPlaybackMode mode,
            float volume = DefaultVolume,
            bool loop = false,
            TimeSpan fadeIn = default,
            TimeSpan fadeOut = default,
            float pitch = DefaultPitch
        )
        {
            Channel = channel ?? throw new ArgumentNullException(nameof(channel));

            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
            }

            if (mode != AudioPlaybackMode.Exclusive && mode != AudioPlaybackMode.Overlapping)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mode),
                    mode,
                    "Playback mode must be a defined AudioPlaybackMode value."
                );
            }

            if (float.IsNaN(volume) || volume < MinVolume || volume > MaxVolume)
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be within [0, 1].");
            }

            if (float.IsNaN(pitch) || float.IsInfinity(pitch) || pitch <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be a finite positive number.");
            }

            if (fadeIn < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(fadeIn),
                    fadeIn,
                    "FadeIn must be greater than or equal to zero."
                );
            }

            if (fadeOut < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(fadeOut),
                    fadeOut,
                    "FadeOut must be greater than or equal to zero."
                );
            }

            Address = address;
            Mode = mode;
            Volume = volume == MinVolume ? MinVolume : volume;
            Pitch = pitch;
            Loop = loop;
            FadeIn = fadeIn;
            FadeOut = fadeOut;
        }

        public AudioChannel Channel { get; }

        public string Address { get; }

        public AudioPlaybackMode Mode { get; }

        public float Volume { get; }

        public float Pitch { get; }

        public bool Loop { get; }

        public TimeSpan FadeIn { get; }

        public TimeSpan FadeOut { get; }

        public static AudioDefinition Exclusive(AudioChannel channel, string address) =>
            new(channel, address, AudioPlaybackMode.Exclusive);

        public static AudioDefinition Overlapping(AudioChannel channel, string address) =>
            new(channel, address, AudioPlaybackMode.Overlapping);

        public AudioDefinition WithMode(AudioPlaybackMode mode) =>
            new(Channel, Address, mode, Volume, Loop, FadeIn, FadeOut, Pitch);

        public AudioDefinition WithVolume(float volume) =>
            new(Channel, Address, Mode, volume, Loop, FadeIn, FadeOut, Pitch);

        public AudioDefinition WithPitch(float pitch) =>
            new(Channel, Address, Mode, Volume, Loop, FadeIn, FadeOut, pitch);

        public AudioDefinition WithLoop(bool loop = true) =>
            new(Channel, Address, Mode, Volume, loop, FadeIn, FadeOut, Pitch);

        public AudioDefinition WithFadeIn(TimeSpan fadeIn) =>
            new(Channel, Address, Mode, Volume, Loop, fadeIn, FadeOut, Pitch);

        public AudioDefinition WithFadeIn(float seconds) => WithFadeIn(SecondsToTimeSpan(seconds, nameof(seconds)));

        public AudioDefinition WithFadeOut(TimeSpan fadeOut) =>
            new(Channel, Address, Mode, Volume, Loop, FadeIn, fadeOut, Pitch);

        public AudioDefinition WithFadeOut(float seconds) => WithFadeOut(SecondsToTimeSpan(seconds, nameof(seconds)));

        public AudioDefinition WithFade(TimeSpan fadeIn, TimeSpan fadeOut) =>
            new(Channel, Address, Mode, Volume, Loop, fadeIn, fadeOut, Pitch);

        public AudioDefinition WithFade(float fadeInSeconds, float fadeOutSeconds) =>
            WithFade(
                SecondsToTimeSpan(fadeInSeconds, nameof(fadeInSeconds)),
                SecondsToTimeSpan(fadeOutSeconds, nameof(fadeOutSeconds))
            );

        public bool Equals(AudioDefinition? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            return ReferenceEquals(Channel, other.Channel)
                && string.Equals(Address, other.Address, StringComparison.Ordinal)
                && Mode == other.Mode
                && Volume.Equals(other.Volume)
                && Pitch.Equals(other.Pitch)
                && Loop == other.Loop
                && FadeIn == other.FadeIn
                && FadeOut == other.FadeOut;
        }

        public override bool Equals(object? obj) => obj is AudioDefinition other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Channel.GetHashCode();
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Address);
                hash = (hash * 397) ^ (int)Mode;
                hash = (hash * 397) ^ Volume.GetHashCode();
                hash = (hash * 397) ^ Pitch.GetHashCode();
                hash = (hash * 397) ^ Loop.GetHashCode();
                hash = (hash * 397) ^ FadeIn.GetHashCode();
                hash = (hash * 397) ^ FadeOut.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(AudioDefinition? left, AudioDefinition? right) =>
            ReferenceEquals(left, right) || (left is not null && left.Equals(right));

        public static bool operator !=(AudioDefinition? left, AudioDefinition? right) => !(left == right);

        internal static TimeSpan SecondsToTimeSpan(float seconds, string paramName)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    seconds,
                    "Duration in seconds must be a finite non-negative number."
                );
            }

            return TimeSpan.FromSeconds(seconds);
        }
    }
}
