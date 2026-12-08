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
            if (mode != AudioPlaybackMode.Exclusive && mode != AudioPlaybackMode.Overlapping)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mode),
                    mode,
                    "Playback mode must be a defined AudioPlaybackMode value."
                );
            }

            if (float.IsNaN(volume) || volume < AudioDefinition.MinVolume || volume > AudioDefinition.MaxVolume)
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be within [0, 1].");
            }

            if (float.IsNaN(pitch) || float.IsInfinity(pitch) || pitch <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be a finite positive number.");
            }

            Mode = mode;
            Volume = volume == AudioDefinition.MinVolume ? AudioDefinition.MinVolume : volume;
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
            var hash = new HashCode();
            hash.Add(Channel);
            hash.Add(Address, StringComparer.Ordinal);
            hash.Add(Mode);
            hash.Add(Volume);
            hash.Add(Pitch);
            hash.Add(Loop);
            return hash.ToHashCode();
        }

        public static bool operator ==(AudioPlaybackEvent left, AudioPlaybackEvent right) => left.Equals(right);

        public static bool operator !=(AudioPlaybackEvent left, AudioPlaybackEvent right) => !left.Equals(right);
    }
}
