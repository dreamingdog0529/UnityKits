using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class ProjectionScratch
    {
        internal readonly List<CompletenessEntry> Completeness = new List<CompletenessEntry>();
        internal readonly List<NodeRecord> Candidates = new List<NodeRecord>();
        internal readonly List<NodeRecord> Included = new List<NodeRecord>();
        internal readonly HashSet<string> IncludedKeys = new HashSet<string>(
            StringComparer.Ordinal
        );
        internal readonly Dictionary<string, int> ChildCounts = new Dictionary<string, int>(
            StringComparer.Ordinal
        );
        internal readonly List<MaterializedNode> Nodes = new List<MaterializedNode>();
        internal readonly List<MaterializedAttribute> Attributes =
            new List<MaterializedAttribute>();
        internal readonly List<MaterializedCapability> Capabilities =
            new List<MaterializedCapability>();
        internal readonly List<StateSourceRegistration> SourceCandidates =
            new List<StateSourceRegistration>();
        internal readonly List<MaterializedSource> Sources = new List<MaterializedSource>();
        internal readonly List<NamedField> Fields = new List<NamedField>();
        internal readonly List<string> RedactedNames = new List<string>();

        private const int RetainedCapacityLimit = 4096;

        private bool inUse;

        internal void Begin()
        {
            if (inUse)
            {
                throw new KernelFaultException(
                    "Nested materialization: the projection scratch has a single user."
                );
            }

            inUse = true;
        }

        internal void End()
        {
            ReleaseAndClamp(Completeness);
            ReleaseAndClamp(Candidates);
            ReleaseAndClamp(Included);
            ReleaseAndClamp(Nodes);
            ReleaseAndClamp(Attributes);
            ReleaseAndClamp(Capabilities);
            ReleaseAndClamp(SourceCandidates);
            ReleaseAndClamp(Sources);
            ReleaseAndClamp(Fields);
            ReleaseAndClamp(RedactedNames);

            var keysOversized = IncludedKeys.Count > RetainedCapacityLimit;
            IncludedKeys.Clear();
            if (keysOversized)
            {
                IncludedKeys.TrimExcess();
            }

            var countsOversized = ChildCounts.Count > RetainedCapacityLimit;
            ChildCounts.Clear();
            if (countsOversized)
            {
                ChildCounts.TrimExcess();
            }

            inUse = false;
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
