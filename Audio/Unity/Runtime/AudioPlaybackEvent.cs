using System;

namespace UnityKits.Audio
{
    public readonly struct AudioPlaybackEvent : IEquatable<AudioPlaybackEvent>
    {
        public AudioPlaybackEvent(
            AudioChannel channel,
            string address,
            AudioPlaybackMode mode,
            float volume,
            float pitch,
            bool loop
        )
        {
            Channel = channel ?? throw new ArgumentNullException(nameof(channel));
            Address = address ?? throw new ArgumentNullException(nameof(address));
            Mode = mode;
            Volume = volume;
            Pitch = pitch;
            Loop = loop;
        }

        public AudioChannel Channel { get; }

        public string Address { get; }

        public AudioPlaybackMode Mode { get; }

        public float Volume { get; }

        public float Pitch { get; }

        public bool Loop { get; }

        public bool Equals(AudioPlaybackEvent other) =>
            ReferenceEquals(Channel, other.Channel)
            && string.Equals(Address, other.Address, StringComparison.Ordinal)
            && Mode == other.Mode
            && Volume.Equals(other.Volume)
            && Pitch.Equals(other.Pitch)
            && Loop == other.Loop;

        public override bool Equals(object? obj) => obj is AudioPlaybackEvent other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Channel?.GetHashCode() ?? 0;
                hash = (hash * 397) ^ (Address is not null ? StringComparer.Ordinal.GetHashCode(Address) : 0);
                hash = (hash * 397) ^ (int)Mode;
                hash = (hash * 397) ^ Volume.GetHashCode();
                hash = (hash * 397) ^ Pitch.GetHashCode();
                hash = (hash * 397) ^ Loop.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(AudioPlaybackEvent left, AudioPlaybackEvent right) => left.Equals(right);

        public static bool operator !=(AudioPlaybackEvent left, AudioPlaybackEvent right) => !left.Equals(right);
    }
}
