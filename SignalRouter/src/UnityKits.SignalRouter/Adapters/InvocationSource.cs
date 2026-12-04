using System;

namespace UnityKits.SignalRouter.Adapters
{
    public interface ISubmissionObserver
    {
        void OnAccepted(OperationId operationId);

        void OnRejected(OperationId operationId, OutcomeReason reason);
    }

    public sealed class ObservedExternalReport
    {
        public ObservedExternalReport(string sourceHint, NodeId? node = null, string? authorKey = null)
        {
            SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint));
            if (node.HasValue && node.Value.IsDefault)
            {
                throw new ArgumentException("A present node must be non-default.", nameof(node));
            }

            if (authorKey != null)
            {
                ContractGrammar.ValidateIdentifier(authorKey, nameof(authorKey));
            }

            Node = node;
            AuthorKey = authorKey;
        }

        public string SourceHint { get; }

        public NodeId? Node { get; }

        public string? AuthorKey { get; }
    }

    public sealed class SourcePublication
    {
        public SourcePublication(string source, SourceDocument document, EventCausation causation = default)
        {
            Source = ContractGrammar.ValidateIdentifier(source, nameof(source));
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Causation = causation;
        }

        public string Source { get; }

        public SourceDocument Document { get; }

        public EventCausation Causation { get; }
    }

    public enum PublicationAnswer
    {
        Accepted,
        Refused,
    }
}
