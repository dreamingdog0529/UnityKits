using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class RecoveryIndex
    {
        internal sealed class PendingEntry
        {
            internal PendingEntry(
                SemanticFingerprint fingerprint,
                Principal principal,
                LogicalOrder order
            )
            {
                Fingerprint = fingerprint;
                Principal = principal;
                Order = order;
            }

            internal SemanticFingerprint Fingerprint { get; }

            internal Principal Principal { get; }

            internal LogicalOrder Order { get; }
        }

        internal sealed class TerminalEntry
        {
            internal TerminalEntry(
                SemanticFingerprint fingerprint,
                Principal principal,
                InteractionOutcome outcome,
                RejectionReason? rejectionReason,
                long expiresAtLogicalTime
            )
            {
                Fingerprint = fingerprint;
                Principal = principal;
                Outcome = outcome;
                RejectionReason = rejectionReason;
                ExpiresAtLogicalTime = expiresAtLogicalTime;
            }

            internal SemanticFingerprint Fingerprint { get; }

            internal Principal Principal { get; }

            internal InteractionOutcome Outcome { get; }

            internal RejectionReason? RejectionReason { get; }

            internal long ExpiresAtLogicalTime { get; }
        }

        private readonly Dictionary<RequestId, PendingEntry> pending =
            new Dictionary<RequestId, PendingEntry>();

        private readonly Dictionary<RequestId, TerminalEntry> terminals =
            new Dictionary<RequestId, TerminalEntry>();

        private readonly DeadlineIndex<RequestId> terminalDeadlines =
            new DeadlineIndex<RequestId>();

        private readonly int pendingCapacity;
        private readonly int terminalCapacity;
        private readonly long retention;

        internal RecoveryIndex(int pendingCapacity, int terminalCapacity, long retentionLogicalTime)
        {
            this.pendingCapacity = pendingCapacity;
            this.terminalCapacity = terminalCapacity;
            retention = retentionLogicalTime;
        }

        internal bool AtCapacity =>
            pending.Count >= pendingCapacity || terminals.Count >= terminalCapacity;

        internal IEnumerable<KeyValuePair<RequestId, PendingEntry>> Pendings => pending;

        internal IEnumerable<KeyValuePair<RequestId, TerminalEntry>> Terminals => terminals;

        internal bool TryGetPending(RequestId request, out PendingEntry entry) =>
            pending.TryGetValue(request, out entry!);

        internal bool TryGetTerminal(RequestId request, out TerminalEntry entry) =>
            terminals.TryGetValue(request, out entry!);

        internal void RegisterPending(
            RequestId request,
            SemanticFingerprint fingerprint,
            Principal principal,
            LogicalOrder order
        )
        {
            pending.Add(request, new PendingEntry(fingerprint, principal, order));
        }

        internal void CommitTerminal(
            RequestId request,
            InteractionOutcome outcome,
            RejectionReason? rejectionReason,
            long nowLogicalTime
        )
        {
            if (!pending.TryGetValue(request, out var entry))
            {
                throw new KernelFaultException("A terminal commit requires a pending entry.");
            }

            pending.Remove(request);
            if (terminals.ContainsKey(request))
            {
                // 防御的な処理です。上書き（受理の重複判定があるので起きるはずは
                // ありません）が起きても、古い期限を残してはいけません。
                terminalDeadlines.Remove(request);
            }

            terminals[request] = new TerminalEntry(
                entry.Fingerprint,
                entry.Principal,
                outcome,
                rejectionReason,
                nowLogicalTime + retention
            );
            terminalDeadlines.Add(request, nowLogicalTime + retention);
        }

        internal bool ExpireTerminals(long nowLogicalTime)
        {
            var any = false;
            while (terminalDeadlines.TryPopExpired(nowLogicalTime, out var request))
            {
                terminals.Remove(request);
                any = true;
            }

            return any;
        }

        internal ValueArray<RequestId> DrainPending()
        {
            var stranded = new List<RequestId>(pending.Keys);
            pending.Clear();
            return ValueArray<RequestId>.From(stranded);
        }
    }
}
