using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter
{
    internal sealed class RecoveryIndex
    {
        internal sealed class PendingEntry
        {
            internal PendingEntry(Digest semanticDigest, Principal principal, long logicalOrder)
            {
                SemanticDigest = semanticDigest;
                Principal = principal;
                LogicalOrder = logicalOrder;
            }

            internal Digest SemanticDigest { get; }

            internal Principal Principal { get; }

            internal long LogicalOrder { get; }
        }

        internal sealed class TerminalEntry
        {
            internal TerminalEntry(Digest semanticDigest, Principal principal, InteractionOutcome outcome, OutcomeReason? rejectionReason, long expiresAtLogicalTime)
            {
                SemanticDigest = semanticDigest;
                Principal = principal;
                Outcome = outcome;
                RejectionReason = rejectionReason;
                ExpiresAtLogicalTime = expiresAtLogicalTime;
            }

            internal Digest SemanticDigest { get; }

            internal Principal Principal { get; }

            internal InteractionOutcome Outcome { get; }

            internal OutcomeReason? RejectionReason { get; }

            internal long ExpiresAtLogicalTime { get; }
        }

        private readonly Dictionary<OperationId, PendingEntry> _pending = new Dictionary<OperationId, PendingEntry>();

        private readonly Dictionary<OperationId, TerminalEntry> _terminals = new Dictionary<OperationId, TerminalEntry>();

        private readonly DeadlineIndex<OperationId> _terminalDeadlines = new DeadlineIndex<OperationId>();

        private readonly int _pendingCapacity;
        private readonly int _terminalCapacity;
        private readonly long _retention;

        internal RecoveryIndex(int pendingCapacity, int terminalCapacity, long retentionLogicalTime)
        {
            _pendingCapacity = pendingCapacity;
            _terminalCapacity = terminalCapacity;
            _retention = retentionLogicalTime;
        }

        internal bool AtCapacity => _pending.Count >= _pendingCapacity || _terminals.Count >= _terminalCapacity;

        internal IEnumerable<KeyValuePair<OperationId, PendingEntry>> Pendings => _pending;

        internal IEnumerable<KeyValuePair<OperationId, TerminalEntry>> Terminals => _terminals;

        internal bool TryGetPending(OperationId operationId, out PendingEntry entry) => _pending.TryGetValue(operationId, out entry!);

        internal bool TryGetTerminal(OperationId operationId, out TerminalEntry entry) => _terminals.TryGetValue(operationId, out entry!);

        internal void RegisterPending(OperationId operationId, Digest semanticDigest, Principal principal, long logicalOrder)
        {
            _pending.Add(operationId, new PendingEntry(semanticDigest, principal, logicalOrder));
        }

        internal void CommitTerminal(OperationId operationId, InteractionOutcome outcome, OutcomeReason? rejectionReason, long nowLogicalTime)
        {
            if (!_pending.TryGetValue(operationId, out var entry))
            {
                throw new KernelFaultException("A terminal commit requires a pending entry.");
            }

            _pending.Remove(operationId);
            if (_terminals.ContainsKey(operationId))
            {
                // 上書きが起きても古い期限を残さない。受理の重複判定があるので起きるはずはないが、防御として処理する
                _terminalDeadlines.Remove(operationId);
            }

            _terminals[operationId] = new TerminalEntry(entry.SemanticDigest, entry.Principal, outcome, rejectionReason, nowLogicalTime + _retention);
            _terminalDeadlines.Add(operationId, nowLogicalTime + _retention);
        }

        internal bool ExpireTerminals(long nowLogicalTime)
        {
            var any = false;
            while (_terminalDeadlines.TryPopExpired(nowLogicalTime, out var operationId))
            {
                _terminals.Remove(operationId);
                any = true;
            }

            return any;
        }

        internal ImmutableArray<OperationId> DrainPending()
        {
            var stranded = new List<OperationId>(_pending.Keys);
            _pending.Clear();
            return ImmutableArray.CreateRange(stranded);
        }
    }
}
