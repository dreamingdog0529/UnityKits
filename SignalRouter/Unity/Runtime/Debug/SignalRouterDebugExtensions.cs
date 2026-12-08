using System;
using UnityKits.Debug;

namespace UnityKits.SignalRouter.Debug
{
    /// <summary>
    /// Provides <see cref="DebugHub"/> integration extensions for <see cref="SignalHost"/>.
    /// </summary>
    public static class SignalRouterDebugExtensions
    {
        /// <summary>
        /// Binds a live diagnostic section for the <see cref="SignalHost"/> to a <see cref="DebugHub"/>.
        /// </summary>
        /// <param name="host">The signal host to inspect.</param>
        /// <param name="hub">The debug hub to register the section on.</param>
        /// <param name="sectionName">The section name in the debug hub.</param>
        /// <returns>An <see cref="IDisposable"/> that unregisters the debug section when disposed.</returns>
        public static IDisposable BindDebug(this SignalHost host, DebugHub hub, string sectionName = "signalRouter")
        {
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));

            return hub.Scope()
                .AddSection(sectionName, () =>
                    new SignalRouterDebugState(
                        host.Revision,
                        host.NodeCount,
                        host.PendingCommandCount,
                        host.IsRecording,
                        host.CurrentRecordingId,
                        host.LastRecordingId
                    )
                )
                .Build();
        }

        private sealed class SignalRouterDebugState
        {
            public SignalRouterDebugState(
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
