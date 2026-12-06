using System;
using Microsoft.Extensions.Logging;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnitySignalHostOptions
    {
        public const int DefaultMaxCommandsPerFrame = 64;
        public const int DefaultMaxHttpRequestsPerFrame = 16;

        public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

        public ILoggerFactory? LoggerFactory { get; set; }

        public ISignalRecordingStore? RecordingStore { get; set; }

        public bool EnableHttpServer { get; set; }

        public SignalHttpServerOptions? HttpServer { get; set; }

        public int MaxCommandsPerFrame { get; set; } = DefaultMaxCommandsPerFrame;

        public int MaxHttpRequestsPerFrame { get; set; } = DefaultMaxHttpRequestsPerFrame;
    }
}
