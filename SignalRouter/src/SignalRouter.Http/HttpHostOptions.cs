using System;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Http
{
    public sealed class HttpHostOptions
    {
        public const string DefaultBindAddress = "http://127.0.0.1:0/";
        public const string DefaultConnectionFilePath = "signalrouter.json";
        public const int DefaultMaxRequestBodyBytes = 1 * 1024 * 1024;
        public const int DefaultRequestTimeoutSeconds = 15;
        public const int DefaultMaxRequestsPerAdvance = 8;
        public const int DefaultMaxQueuedRequests = 64;

        public string BindAddress { get; set; } = DefaultBindAddress;

        public string? ConnectionFilePath { get; set; } = DefaultConnectionFilePath;

        public int MaxRequestBodyBytes { get; set; } = DefaultMaxRequestBodyBytes;

        public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);

        public int MaxRequestsPerAdvance { get; set; } = DefaultMaxRequestsPerAdvance;

        public int MaxQueuedRequests { get; set; } = DefaultMaxQueuedRequests;

        public ISessionStore? SessionStore { get; set; }

        public IReplayEnvironmentFactory? ReplayEnvironmentFactory { get; set; }
    }
}
