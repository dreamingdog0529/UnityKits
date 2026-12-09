using System;

namespace UnityKits.Audio
{
    public readonly struct AudioPlaybackHandle : IEquatable<AudioPlaybackHandle>
    {
        private readonly IAudioPlaybackHandleController? _controller;
        private readonly int _id;
        private readonly long _generation;

        public static AudioPlaybackHandle Invalid => default;

        public AudioPlaybackHandle(IAudioPlaybackHandleController controller, int id, long generation)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
            if (id < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(id), id, "Handle id must be non-negative.");
            }

            if (generation <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(generation),
                    generation,
                    "Handle generation must be positive."
                );
            }

            _id = id;
            _generation = generation;
        }

        public bool IsValid => _controller is not null && _generation > 0;

        public bool IsAlive => _controller is not null && _generation > 0 && _controller.IsAlive(_id, _generation);

        public void Stop()
        {
            if (_controller is not null && _generation > 0)
            {
                _controller.Stop(_id, _generation);
            }
        }

        public void SetPosition(AudioPosition position)
        {
            if (_controller is not null && _generation > 0)
            {
                _controller.SetPosition(_id, _generation, position);
            }
        }

        public bool Equals(AudioPlaybackHandle other) =>
            ReferenceEquals(_controller, other._controller) && _id == other._id && _generation == other._generation;

        public override bool Equals(object? obj) => obj is AudioPlaybackHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_controller, _id, _generation);

        public static bool operator ==(AudioPlaybackHandle left, AudioPlaybackHandle right) => left.Equals(right);

        public static bool operator !=(AudioPlaybackHandle left, AudioPlaybackHandle right) => !left.Equals(right);
    }
}
