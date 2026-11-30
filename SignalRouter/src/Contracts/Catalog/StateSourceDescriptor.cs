using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public enum StateSourceClass
    {
        RevisionBound,

        Sampled,
    }

    public readonly struct SourceFieldSchema : IEquatable<SourceFieldSchema>
    {
        public SourceFieldSchema(string name, FieldType type, Sensitivity sensitivity)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            Type = type;
            Sensitivity = sensitivity;
        }

        public string Name { get; }

        public FieldType Type { get; }

        public Sensitivity Sensitivity { get; }

        public bool Equals(SourceFieldSchema other) =>
            string.Equals(Name, other.Name, StringComparison.Ordinal)
            && Type == other.Type
            && Sensitivity == other.Sensitivity;

        public override bool Equals(object? obj) => obj is SourceFieldSchema other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(
                StringComparer.Ordinal.GetHashCode(Name),
                (int)Type
            );
            return ContractGrammar.CombineHashes(hash, (int)Sensitivity);
        }

        public static bool operator ==(SourceFieldSchema left, SourceFieldSchema right) =>
            left.Equals(right);

        public static bool operator !=(SourceFieldSchema left, SourceFieldSchema right) =>
            !left.Equals(right);
    }

    public sealed class StateSourceContractDescriptor
    {
        public StateSourceContractDescriptor(
            StateSourceContractRef contract,
            ValueArray<SourceFieldSchema> fields,
            bool agentVisible,
            bool recordVisible,
            int maxDocumentBytes
        )
        {
            if (contract.IsDefault)
            {
                throw new ArgumentException(
                    "Descriptor requires a non-default contract reference.",
                    nameof(contract)
                );
            }

            if (maxDocumentBytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDocumentBytes),
                    "Document byte ceiling must be positive."
                );
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                if (!names.Add(field.Name))
                {
                    throw new ArgumentException("Field names must be unique.", nameof(fields));
                }
            }

            Contract = contract;
            Fields = fields;
            AgentVisible = agentVisible;
            RecordVisible = recordVisible;
            MaxDocumentBytes = maxDocumentBytes;
        }

        public StateSourceContractRef Contract { get; }

        public ValueArray<SourceFieldSchema> Fields { get; }

        public bool AgentVisible { get; }

        public bool RecordVisible { get; }

        public int MaxDocumentBytes { get; }
    }

    public sealed class StateSourceRegistration
    {
        public StateSourceRegistration(
            StateSourceKey key,
            StateSourceContractDescriptor descriptor,
            StateSourceClass sourceClass,
            ISampledSourceReader? sampledReader = null,
            long? freshnessBoundLogicalTime = null
        )
        {
            if (key.IsDefault)
            {
                throw new ArgumentException(
                    "Registration requires a non-default key.",
                    nameof(key)
                );
            }

            if (sourceClass == StateSourceClass.Sampled)
            {
                if (sampledReader == null)
                {
                    throw new ArgumentException(
                        "A sampled source requires its reader.",
                        nameof(sampledReader)
                    );
                }

                if (!freshnessBoundLogicalTime.HasValue || freshnessBoundLogicalTime.Value < 1)
                {
                    throw new ArgumentException(
                        "A sampled source requires a positive declared freshness bound.",
                        nameof(freshnessBoundLogicalTime)
                    );
                }
            }
            else
            {
                if (sampledReader != null || freshnessBoundLogicalTime.HasValue)
                {
                    throw new ArgumentException(
                        "A revision-bound source receives documents through publication, not a reader.",
                        nameof(sampledReader)
                    );
                }
            }

            Key = key;
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            SourceClass = sourceClass;
            SampledReader = sampledReader;
            FreshnessBoundLogicalTime = freshnessBoundLogicalTime;
        }

        public StateSourceKey Key { get; }

        public StateSourceContractDescriptor Descriptor { get; }

        public StateSourceClass SourceClass { get; }

        public ISampledSourceReader? SampledReader { get; }

        public long? FreshnessBoundLogicalTime { get; }
    }
}
