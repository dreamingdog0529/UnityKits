using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class ProjectionScratch
    {
        internal readonly List<CompletenessEntry> _completeness = new List<CompletenessEntry>();
        internal readonly List<NodeRecord> _candidates = new List<NodeRecord>();
        internal readonly List<NodeRecord> _included = new List<NodeRecord>();
        internal readonly HashSet<string> _includedKeys = new HashSet<string>(
            StringComparer.Ordinal
        );
        internal readonly Dictionary<string, int> _childCounts = new Dictionary<string, int>(
            StringComparer.Ordinal
        );
        internal readonly List<MaterializedNode> _nodes = new List<MaterializedNode>();
        internal readonly List<MaterializedAttribute> _attributes =
            new List<MaterializedAttribute>();
        internal readonly List<MaterializedCapability> _capabilities =
            new List<MaterializedCapability>();
        internal readonly List<StateSourceRegistration> _sourceCandidates =
            new List<StateSourceRegistration>();
        internal readonly List<MaterializedSource> _sources = new List<MaterializedSource>();
        internal readonly List<NamedField> _fields = new List<NamedField>();
        internal readonly List<string> _redactedNames = new List<string>();

        private const int RetainedCapacityLimit = 4096;

        private bool _inUse;

        internal void Begin()
        {
            if (_inUse)
            {
                throw new KernelFaultException(
                    "Nested materialization: the projection scratch has a single user."
                );
            }

            _inUse = true;
        }

        internal void End()
        {
            ReleaseAndClamp(_completeness);
            ReleaseAndClamp(_candidates);
            ReleaseAndClamp(_included);
            ReleaseAndClamp(_nodes);
            ReleaseAndClamp(_attributes);
            ReleaseAndClamp(_capabilities);
            ReleaseAndClamp(_sourceCandidates);
            ReleaseAndClamp(_sources);
            ReleaseAndClamp(_fields);
            ReleaseAndClamp(_redactedNames);

            var keysOversized = _includedKeys.Count > RetainedCapacityLimit;
            _includedKeys.Clear();
            if (keysOversized)
            {
                _includedKeys.TrimExcess();
            }

            var countsOversized = _childCounts.Count > RetainedCapacityLimit;
            _childCounts.Clear();
            if (countsOversized)
            {
                _childCounts.TrimExcess();
            }

            _inUse = false;
        }

        private static void ReleaseAndClamp<T>(List<T> buffer)
        {
            buffer.Clear();
            if (buffer.Capacity > RetainedCapacityLimit)
            {
                buffer.Capacity = RetainedCapacityLimit;
            }
        }
    }
}
