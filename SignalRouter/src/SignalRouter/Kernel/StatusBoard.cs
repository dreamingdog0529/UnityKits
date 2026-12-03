using System;
using System.Collections.Generic;
using System.Threading;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public interface IKernelQueries
    {
        QueryAnswer Query(RequestId request, Principal principal);
    }

    internal sealed class StatusBoard : IKernelQueries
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

        private Dictionary<RequestId, Entry> _snapshot = new Dictionary<RequestId, Entry>();

        public QueryAnswer Query(RequestId request, Principal principal)
        {
            if (request.IsDefault)
            {
                throw new ArgumentException("Query requires a non-default RequestId.", nameof(request));
            }

            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            var current = Volatile.Read(ref _snapshot);
            if (!current.TryGetValue(request, out var entry) || !entry.Principal.Equals(principal))
            {
                return QueryAnswer.OutcomeUnknown;
            }

            return entry.Answer;
        }

        internal void Publish(IEnumerable<KeyValuePair<RequestId, Entry>> entries)
        {
            var next = new Dictionary<RequestId, Entry>();
            foreach (var pair in entries)
            {
                next[pair.Key] = pair.Value;
            }

            Volatile.Write(ref _snapshot, next);
        }
    }
}
