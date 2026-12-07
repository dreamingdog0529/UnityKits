using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public sealed class LoggingOptions
    {
        private readonly Dictionary<string, LogLevel> _categoryLevels = new(StringComparer.Ordinal);

        public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;

        public int BufferCapacity { get; set; } = LogBuffer.DefaultCapacity;

        public bool EnableRollingFile { get; set; } = true;

        public RollingFileLoggerOptions RollingFile { get; } = new();

        public TimeProvider? TimeProvider { get; set; }

        public Action<ILoggingBuilder>? ConfigureBuilder { get; set; }

        internal IReadOnlyDictionary<string, LogLevel> CategoryLevels => _categoryLevels;

        public LoggingOptions WithMinimumLevel(LogLevel minimumLevel)
        {
            MinimumLevel = minimumLevel;
            return this;
        }

        public LoggingOptions WithCategoryLevel(string categoryPrefix, LogLevel level)
        {
            if (categoryPrefix is null)
            {
                throw new ArgumentNullException(nameof(categoryPrefix));
            }

            if (string.IsNullOrWhiteSpace(categoryPrefix))
            {
                throw new ArgumentException(
                    "Category prefix must not be empty or white space.",
                    nameof(categoryPrefix)
                );
            }

            _categoryLevels[categoryPrefix] = level;
            return this;
        }

        public LoggingOptions WithBufferCapacity(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    capacity,
                    "BufferCapacity must be greater than zero."
                );
            }

            BufferCapacity = capacity;
            return this;
        }

        public LoggingOptions WithRollingFile(Action<RollingFileLoggerOptions> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            EnableRollingFile = true;
            configure(RollingFile);
            return this;
        }

        public LoggingOptions WithoutRollingFile()
        {
            EnableRollingFile = false;
            return this;
        }

        public LoggingOptions WithTimeProvider(TimeProvider timeProvider)
        {
            TimeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        public LoggingOptions WithBuilder(Action<ILoggingBuilder> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            ConfigureBuilder += configure;
            return this;
        }
    }
}
