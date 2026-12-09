using System;

namespace UnityKits.Audio
{
    public sealed class AudioDefinition : IEquatable<AudioDefinition>
    {
        internal const float MinVolume = 0f;
        internal const float MaxVolume = 1f;
        internal const float DefaultVolume = 1f;
        internal const float DefaultPitch = 1f;
        public const int DefaultPriority = 0;
        private static readonly double _maxFadeSeconds = TimeSpan.MaxValue.TotalSeconds;

        public AudioDefinition(
            AudioChannel channel,
            string address,
            AudioPlaybackMode mode,
            float volume = DefaultVolume,
            bool loop = false,
            TimeSpan fadeIn = default,
            TimeSpan fadeOut = default,
            float pitch = DefaultPitch,
            int priority = DefaultPriority,
            AudioPosition? position = null,
            IAudioPositionSource? positionSource = null,
            AudioSpatialSettings? spatialSettings = null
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
            Priority = priority;
            Position = position;
            PositionSource = positionSource;
            SpatialSettings = spatialSettings
                ?? (
                    position.HasValue || positionSource is not null
                        ? AudioSpatialSettings.ThreeDimensional
                        : AudioSpatialSettings.TwoDimensional
                );
        }

        public AudioChannel Channel { get; }

        public string Address { get; }

        public AudioPlaybackMode Mode { get; }

        public float Volume { get; }

        public float Pitch { get; }

        public bool Loop { get; }

        public TimeSpan FadeIn { get; }

        public TimeSpan FadeOut { get; }

        public int Priority { get; }

        public AudioPosition? Position { get; }

        public IAudioPositionSource? PositionSource { get; }

        public AudioSpatialSettings SpatialSettings { get; }

        public static AudioDefinition Exclusive(AudioChannel channel, string address) =>
            new(channel, address, AudioPlaybackMode.Exclusive);

        public static AudioDefinition Overlapping(AudioChannel channel, string address) =>
            new(channel, address, AudioPlaybackMode.Overlapping);

        public AudioDefinition WithMode(AudioPlaybackMode mode) =>
            new(
                Channel,
                Address,
                mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithVolume(float volume) =>
            new(
                Channel,
                Address,
                Mode,
                volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithPitch(float pitch) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithLoop(bool loop = true) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithFadeIn(TimeSpan fadeIn) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                fadeIn,
                FadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithFadeIn(float seconds) => WithFadeIn(SecondsToTimeSpan(seconds, nameof(seconds)));

        public AudioDefinition WithFadeOut(TimeSpan fadeOut) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                fadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithFadeOut(float seconds) => WithFadeOut(SecondsToTimeSpan(seconds, nameof(seconds)));

        public AudioDefinition WithFade(TimeSpan fadeIn, TimeSpan fadeOut) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                fadeIn,
                fadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithFade(float fadeInSeconds, float fadeOutSeconds) =>
            WithFade(
                SecondsToTimeSpan(fadeInSeconds, nameof(fadeInSeconds)),
                SecondsToTimeSpan(fadeOutSeconds, nameof(fadeOutSeconds))
            );

        public AudioDefinition WithPriority(int priority) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                priority,
                Position,
                PositionSource,
                SpatialSettings
            );

        public AudioDefinition WithPosition(AudioPosition position) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                position,
                null,
                SpatialSettings.IsThreeDimensional ? SpatialSettings : AudioSpatialSettings.ThreeDimensional
            );

        public AudioDefinition WithPositionSource(IAudioPositionSource positionSource)
        {
            if (positionSource is null)
            {
                throw new ArgumentNullException(nameof(positionSource));
            }

            return new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                null,
                positionSource,
                SpatialSettings.IsThreeDimensional ? SpatialSettings : AudioSpatialSettings.ThreeDimensional
            );
        }

        public AudioDefinition WithSpatialSettings(AudioSpatialSettings spatialSettings) =>
            new(
                Channel,
                Address,
                Mode,
                Volume,
                Loop,
                FadeIn,
                FadeOut,
                Pitch,
                Priority,
                Position,
                PositionSource,
                spatialSettings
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
                && FadeOut == other.FadeOut
                && Priority == other.Priority
                && Nullable.Equals(Position, other.Position)
                && ReferenceEquals(PositionSource, other.PositionSource)
                && SpatialSettings.Equals(other.SpatialSettings);
        }

        public override bool Equals(object? obj) => obj is AudioDefinition other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Channel);
            hash.Add(Address, StringComparer.Ordinal);
            hash.Add(Mode);
            hash.Add(Volume);
            hash.Add(Pitch);
            hash.Add(Loop);
            hash.Add(FadeIn);
            hash.Add(FadeOut);
            hash.Add(Priority);
            hash.Add(Position);
            hash.Add(PositionSource);
            hash.Add(SpatialSettings);
            return hash.ToHashCode();
        }

        public static bool operator ==(AudioDefinition? left, AudioDefinition? right) =>
            ReferenceEquals(left, right) || (left is not null && left.Equals(right));

        public static bool operator !=(AudioDefinition? left, AudioDefinition? right) => !(left == right);

        internal static TimeSpan SecondsToTimeSpan(float seconds, string paramName)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f || seconds >= _maxFadeSeconds)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    seconds,
                    "Duration in seconds must be a finite non-negative number within TimeSpan range."
                );
            }

            return TimeSpan.FromSeconds(seconds);
        }
    }
}
