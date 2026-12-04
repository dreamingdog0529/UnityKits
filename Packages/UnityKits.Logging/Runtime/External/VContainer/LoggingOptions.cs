#if LOGGING_VCONTAINER_SUPPORT

using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public sealed class LoggingOptions
    {
        public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;

        public int BufferCapacity { get; set; } = LogBuffer.DefaultCapacity;

        public RollingFileLoggerOptions RollingFile { get; } = new();

        public Action<ILoggingBuilder>? ConfigureBuilder { get; set; }
    }
}

#endif
