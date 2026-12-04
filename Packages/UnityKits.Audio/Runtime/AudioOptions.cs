namespace UnityKits.Audio
{
    public sealed class AudioOptions
    {
        private const int DefaultPooledSourceCount = 8;
        internal const int MinPooledSourceCount = 1;

        public int PooledSourceCount { get; set; } = DefaultPooledSourceCount;

        public bool DontDestroyOnLoad { get; set; } = true;
    }
}
