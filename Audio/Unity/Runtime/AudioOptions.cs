using System;

namespace UnityKits.Audio
{
    public sealed class AudioOptions
    {
        public const int DefaultPooledSourceCount = 8;
        public const int MinPooledSourceCount = 1;

        private int _pooledSourceCount = DefaultPooledSourceCount;

        public int PooledSourceCount
        {
            get => _pooledSourceCount;
            set
            {
                if (value < MinPooledSourceCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "PooledSourceCount must be at least 1."
                    );
                }

                _pooledSourceCount = value;
            }
        }

        public bool DontDestroyOnLoad { get; set; } = true;
    }
}
