namespace UnityKits.Logging
{
    public sealed class RollingFileLoggerOptions
    {
        public const long DefaultMaxTotalBytes = 32L * 1024 * 1024;

        public string? LogDirectory { get; set; }

        public long MaxTotalBytes { get; set; } = DefaultMaxTotalBytes;
    }
}
