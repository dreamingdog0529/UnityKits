using System;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    public sealed class RollingFileLoggerOptions
    {
        public const long DefaultMaxTotalBytes = 32L * 1024 * 1024;
        public const int DefaultRollingSizeKB = 1024;
        public const string DefaultFileNamePrefix = LogFileRetention.DefaultFileNamePrefix;

        public string? LogDirectory { get; set; }

        public long MaxTotalBytes { get; set; } = DefaultMaxTotalBytes;

        public int RollingSizeKB { get; set; } = DefaultRollingSizeKB;

        public RollingInterval RollingInterval { get; set; } = RollingInterval.Day;

        public string FileNamePrefix { get; set; } = DefaultFileNamePrefix;

        public TimeProvider? TimeProvider { get; set; }

        public Action<ZLoggerRollingFileOptions>? ConfigureZLogger { get; set; }

        public RollingFileLoggerOptions WithLogDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Log directory must not be empty or white space.", nameof(directory));
            }

            LogDirectory = directory;
            return this;
        }

        public RollingFileLoggerOptions WithMaxTotalBytes(long maxTotalBytes)
        {
            if (maxTotalBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTotalBytes),
                    maxTotalBytes,
                    "MaxTotalBytes must be greater than zero."
                );
            }

            MaxTotalBytes = maxTotalBytes;
            return this;
        }

        public RollingFileLoggerOptions WithRollingSizeKB(int rollingSizeKB)
        {
            if (rollingSizeKB <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rollingSizeKB),
                    rollingSizeKB,
                    "RollingSizeKB must be greater than zero."
                );
            }

            RollingSizeKB = rollingSizeKB;
            return this;
        }

        public RollingFileLoggerOptions WithRollingInterval(RollingInterval interval)
        {
            RollingInterval = interval;
            return this;
        }

        public RollingFileLoggerOptions WithFileNamePrefix(string prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                throw new ArgumentException("File name prefix must not be empty or white space.", nameof(prefix));
            }

            FileNamePrefix = prefix;
            return this;
        }

        public RollingFileLoggerOptions WithTimeProvider(TimeProvider timeProvider)
        {
            TimeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        public RollingFileLoggerOptions WithZLogger(Action<ZLoggerRollingFileOptions> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            ConfigureZLogger += configure;
            return this;
        }
    }
}
