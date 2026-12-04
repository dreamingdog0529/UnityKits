using System;
using Microsoft.Extensions.Logging;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Http;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnitySignalRouterOptions
    {
        public const string DefaultInstanceIdPrefix = "unity";

        public string InstanceIdPrefix { get; set; } = DefaultInstanceIdPrefix;

        public int MaxTurnsPerPhase { get; set; } = UnityAdvanceHost.DefaultMaxTurnsPerPhase;

        public TimeSpan MaxAdvanceDuration { get; set; } = UnityAdvanceHost.DefaultMaxAdvanceDuration;

        public bool EnableHttpHost { get; set; }

        public HttpHostOptions HttpHost { get; set; }

        public SecurityOptions Security { get; set; }

        public RedactionOptions Redaction { get; set; }

        public ISessionStore SessionStore { get; set; }

        public RecordingOptions Recording { get; set; }

        public ISessionRecorder Recorder { get; set; }

        public KernelLimits Limits { get; set; }

        public ILogger<SignalRouterKernel> Logger { get; set; }
    }
}
