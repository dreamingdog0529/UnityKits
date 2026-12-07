using System;

namespace UnityKits.Audio
{
    public sealed class AudioOptions
    {
        public const int DefaultPooledSourceCount = 8;
        public const int MinPooledSourceCount = 1;

        public int PooledSourceCount { get; set; } = DefaultPooledSourceCount;

        public bool DontDestroyOnLoad { get; set; } = true;

        public AudioOptions WithPooledSourceCount(int pooledSourceCount)
        {
            if (pooledSourceCount < MinPooledSourceCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pooledSourceCount),
                    pooledSourceCount,
                    "PooledSourceCount must be at least 1."
                );
            }

            PooledSourceCount = pooledSourceCount;
            return this;
        }

        public AudioOptions WithDontDestroyOnLoad(bool dontDestroyOnLoad = true)
        {
            DontDestroyOnLoad = dontDestroyOnLoad;
            return this;
        }
    }
}
