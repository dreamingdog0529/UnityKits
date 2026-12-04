using System;

namespace UnityKits.Audio
{
    // Implemented as a sealed class rather than a record so Unity's .NET Standard 2.1 target does not require an IsExternalInit polyfill.
    public sealed class AudioDefinition : IEquatable<AudioDefinition>
    {
        private const float MinVolume = 0f;
        private const float MaxVolume = 1f;
        private const float DefaultVolume = 1f;

        public AudioDefinition(AudioChannel channel, string address, AudioPlaybackMode mode, float volume = DefaultVolume, bool loop = false, TimeSpan fadeIn = default, TimeSpan fadeOut = default)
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
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Playback mode must be a defined AudioPlaybackMode value.");
            }

            if (float.IsNaN(volume) || volume < MinVolume || volume > MaxVolume)
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be within [0, 1].");
            }

            if (fadeIn < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(fadeIn), fadeIn, "FadeIn must be greater than or equal to zero.");
            }

            if (fadeOut < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(fadeOut), fadeOut, "FadeOut must be greater than or equal to zero.");
            }

            Address = address;
            Mode = mode;
            Volume = volume == MinVolume ? MinVolume : volume;
            Loop = loop;
            FadeIn = fadeIn;
            FadeOut = fadeOut;
        }

        public AudioChannel Channel { get; }

        public string Address { get; }

        public AudioPlaybackMode Mode { get; }

        public float Volume { get; }

        public bool Loop { get; }

        public TimeSpan FadeIn { get; }

        public TimeSpan FadeOut { get; }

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

            return ReferenceEquals(Channel, other.Channel) && string.Equals(Address, other.Address, StringComparison.Ordinal) && Mode == other.Mode && Volume.Equals(other.Volume) && Loop == other.Loop && FadeIn == other.FadeIn && FadeOut == other.FadeOut;
        }

        public override bool Equals(object? obj) => obj is AudioDefinition other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Channel, StringComparer.Ordinal.GetHashCode(Address), Mode, Volume, Loop, FadeIn, FadeOut);

        public static bool operator ==(AudioDefinition? left, AudioDefinition? right) => ReferenceEquals(left, right) || (left is not null && left.Equals(right));

        public static bool operator !=(AudioDefinition? left, AudioDefinition? right) => !(left == right);
    }
}
