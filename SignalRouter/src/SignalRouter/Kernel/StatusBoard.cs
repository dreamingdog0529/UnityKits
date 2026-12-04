using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityKits.SignalRouter
{
    internal sealed class StatusBoard
    {
        internal sealed class Entry
        {
            internal Entry(Principal principal, QueryAnswer answer)
            {
                Principal = principal;
                Answer = answer;
            }

            internal Principal Principal { get; }

            internal QueryAnswer Answer { get; }
        }

        private Dictionary<OperationId, Entry> _snapshot = new Dictionary<OperationId, Entry>();

        internal QueryAnswer Query(OperationId operationId, Principal? principal)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Query requires a non-default OperationId.", nameof(operationId));
            }

            var current = Volatile.Read(ref _snapshot);
            if (!current.TryGetValue(operationId, out var entry))
            {
                return QueryAnswer.OutcomeUnknown;
            }

            if (principal != null && !entry.Principal.Equals(principal))
            {
                return QueryAnswer.OutcomeUnknown;
            }

            return entry.Answer;
        }

        internal void Publish(IEnumerable<KeyValuePair<OperationId, Entry>> entries)
        {
            var next = new Dictionary<OperationId, Entry>();
            foreach (var pair in entries)
            {
                next[pair.Key] = pair.Value;
            }

            Volatile.Write(ref _snapshot, next);
        }
    }
}
