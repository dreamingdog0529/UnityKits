using System;
using UnityKits.Debug;

namespace UnityKits.SignalRouter.Debug
{
    /// <summary>
    /// <see cref="SignalHost"/> 向けの <see cref="DebugHub"/> 連携拡張を提供する。
    /// </summary>
    public static class SignalRouterDebugExtensions
    {
        /// <summary>
        /// <see cref="SignalHost"/> のライブ診断セクションを <see cref="DebugHub"/> にバインドする。
        /// </summary>
        /// <param name="host">検査するシグナルホスト。</param>
        /// <param name="hub">セクションを登録するデバッグハブ。</param>
        /// <param name="sectionName">デバッグハブ内のセクション名。</param>
        /// <returns>破棄されたときにデバッグセクションの登録を解除する <see cref="IDisposable"/> を返す。</returns>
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
