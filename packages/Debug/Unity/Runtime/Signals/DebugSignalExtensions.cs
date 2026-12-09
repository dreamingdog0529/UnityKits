using System;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug
{
    public static class DebugSignalExtensions
    {
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        public static IDisposable BindSignalHost(this DebugHub hub, SignalHost host, string sectionName = "signals")
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));

            return hub.Scope()
                .AddSection(
                    sectionName,
                    () =>
                        new SignalHostDebugState(
                            host.Revision,
                            host.NodeCount,
                            host.PendingCommandCount,
                            host.IsRecording,
                            host.CurrentRecordingId,
                            host.LastRecordingId
                        ),
                    _jsonOptions
                )
                .Build();
        }

        public static IDisposable BindDebug(this SignalHost host, DebugHub hub, string sectionName = "signals") =>
            hub.BindSignalHost(host, sectionName);

        private sealed class SignalHostDebugState
        {
            public SignalHostDebugState(
                long revision,
                int nodeCount,
                int pendingCommandCount,
                bool isRecording,
                string? currentRecordingId,
                string? lastRecordingId
            )
            {
                Revision = revision;
                NodeCount = nodeCount;
                PendingCommandCount = pendingCommandCount;
                IsRecording = isRecording;
                CurrentRecordingId = currentRecordingId;
                LastRecordingId = lastRecordingId;
            }

            public long Revision { get; }

            public int NodeCount { get; }

            public int PendingCommandCount { get; }

            public bool IsRecording { get; }

            public string? CurrentRecordingId { get; }

            public string? LastRecordingId { get; }
        }
    }
}
