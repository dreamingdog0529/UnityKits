using System;
using UnityKits.Debug;

namespace UnityKits.SignalRouter.Debug
{
    public static class SignalRouterDebugExtensions
    {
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
                    new
                    {
                        revision = host.Revision,
                        nodeCount = host.NodeCount,
                        pendingCommandCount = host.PendingCommandCount,
                        isRecording = host.IsRecording,
                        currentRecordingId = host.CurrentRecordingId,
                        lastRecordingId = host.LastRecordingId,
                    }
                )
                .Build();
        }
    }
}
