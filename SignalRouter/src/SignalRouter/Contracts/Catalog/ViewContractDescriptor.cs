using System;

namespace UnityKits.SignalRouter
{
    public enum ViewFamily
    {
        Agent,
        Record,
    }

    public sealed class ViewContractDescriptor
    {
        public const string RootScope = "root";

        public ViewContractDescriptor(string viewId, ViewFamily family, string scope, int maxNodes, int maxFieldBytes, bool includeKeylessNodes, string version = ContractGrammar.DefaultVersion)
        {
            ViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId));
            Version = ContractGrammar.ValidateVersion(version, nameof(version));

            if (maxNodes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxNodes), "MaxNodes is at least one.");
            }

            if (maxFieldBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxFieldBytes), "MaxFieldBytes is at least one.");
            }

            if (family == ViewFamily.Record && includeKeylessNodes)
            {
                throw new ArgumentException("A Record-family view MUST exclude keyless nodes.", nameof(includeKeylessNodes));
            }

            Family = family;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            MaxNodes = maxNodes;
            MaxFieldBytes = maxFieldBytes;
            IncludeKeylessNodes = includeKeylessNodes;
        }

        public string ViewId { get; }

        public string Version { get; }

        public ViewFamily Family { get; }

        public string Scope { get; }

        public int MaxNodes { get; }

        public int MaxFieldBytes { get; }

        public bool IncludeKeylessNodes { get; }
    }
}
