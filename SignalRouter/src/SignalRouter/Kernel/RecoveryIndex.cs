using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal sealed class RecoveryIndex
    {
        internal sealed class PendingEntry
        {
            internal PendingEntry(SemanticFingerprint fingerprint, Principal principal, LogicalOrder order)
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
            internal TerminalEntry(SemanticFingerprint fingerprint, Principal principal, InteractionOutcome outcome, OutcomeReason? rejectionReason, long expiresAtLogicalTime)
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

            internal OutcomeReason? RejectionReason { get; }

            internal long ExpiresAtLogicalTime { get; }
        }

        private readonly Dictionary<RequestId, PendingEntry> _pending = new Dictionary<RequestId, PendingEntry>();

        private readonly Dictionary<RequestId, TerminalEntry> _terminals = new Dictionary<RequestId, TerminalEntry>();

        private readonly DeadlineIndex<RequestId> _terminalDeadlines = new DeadlineIndex<RequestId>();

        private readonly int _pendingCapacity;
        private readonly int _terminalCapacity;
        private readonly long _retention;

        internal RecoveryIndex(int pendingCapacity, int terminalCapacity, long retentionLogicalTime)
        {
            this._pendingCapacity = pendingCapacity;
            this._terminalCapacity = terminalCapacity;
            _retention = retentionLogicalTime;
        }

        internal bool AtCapacity => _pending.Count >= _pendingCapacity || _terminals.Count >= _terminalCapacity;

        internal IEnumerable<KeyValuePair<RequestId, PendingEntry>> Pendings => _pending;

        internal IEnumerable<KeyValuePair<RequestId, TerminalEntry>> Terminals => _terminals;

        internal bool TryGetPending(RequestId request, out PendingEntry entry) => _pending.TryGetValue(request, out entry!);

        internal bool TryGetTerminal(RequestId request, out TerminalEntry entry) => _terminals.TryGetValue(request, out entry!);

        internal void RegisterPending(RequestId request, SemanticFingerprint fingerprint, Principal principal, LogicalOrder order)
        {
            _pending.Add(request, new PendingEntry(fingerprint, principal, order));
        }

        internal void CommitTerminal(RequestId request, InteractionOutcome outcome, OutcomeReason? rejectionReason, long nowLogicalTime)
        {
            if (!_pending.TryGetValue(request, out var entry))
            {
                throw new KernelFaultException("A terminal commit requires a pending entry.");
            }

            _pending.Remove(request);
            if (_terminals.ContainsKey(request))
            {
                // 上書きが起きても古い期限を残さない。受理の重複判定があるので起きるはずはないが、防御として処理する
                _terminalDeadlines.Remove(request);
            }

            _terminals[request] = new TerminalEntry(entry.Fingerprint, entry.Principal, outcome, rejectionReason, nowLogicalTime + _retention);
            _terminalDeadlines.Add(request, nowLogicalTime + _retention);
        }

        internal bool ExpireTerminals(long nowLogicalTime)
        {
            var any = false;
            while (_terminalDeadlines.TryPopExpired(nowLogicalTime, out var request))
            {
                _terminals.Remove(request);
                any = true;
            }

            return any;
        }

        internal ImmutableArray<RequestId> DrainPending()
        {
            var stranded = new List<RequestId>(_pending.Keys);
            _pending.Clear();
            return ImmutableArray.CreateRange(stranded);
        }
    }
}
