using System;
using SignalRouter.Contracts;

namespace SignalRouter.AdapterSdk
{
    public interface ISubmissionObserver
    {
        void OnAccepted(RequestId request);

        void OnRejected(RequestId request, RejectionReason reason);
    }

    public sealed class IntentSubmission
    {
        public IntentSubmission(
            RequestId request,
            CapabilityContractRef capability,
            TargetReference target,
            InvocationPayload payload,
            IdentityEnvelope envelope,
            ISubmissionObserver? observer
        )
        {
            if (request.IsDefault)
            {
                throw new ArgumentException(
                    "Submission requires a non-default RequestId.",
                    nameof(request)
                );
            }

            if (capability.IsDefault)
            {
                throw new ArgumentException(
                    "Submission requires a non-default capability.",
                    nameof(capability)
                );
            }

            if (target.IsDefault)
            {
                throw new ArgumentException(
                    "Submission requires a non-default target.",
                    nameof(target)
                );
            }

            Request = request;
            Capability = capability;
            Target = target;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
            Observer = observer;
        }

        public RequestId Request { get; }

        public CapabilityContractRef Capability { get; }

        public TargetReference Target { get; }

        public InvocationPayload Payload { get; }

        public IdentityEnvelope Envelope { get; }

        public ISubmissionObserver? Observer { get; }
    }

    public sealed class ObservedExternalReport
    {
        public ObservedExternalReport(string sourceHint, NodeRef? node, AuthorKey? authorKey)
        {
            SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint));
            if (node.HasValue && node.Value.IsDefault)
            {
                throw new ArgumentException("A present node must be non-default.", nameof(node));
            }

            if (authorKey.HasValue && authorKey.Value.IsDefault)
            {
                throw new ArgumentException(
                    "A present author key must be non-default.",
                    nameof(authorKey)
                );
            }

            Node = node;
            AuthorKey = authorKey;
        }

        public string SourceHint { get; }

        public NodeRef? Node { get; }

        public AuthorKey? AuthorKey { get; }
    }

    public sealed class SourcePublication
    {
        public SourcePublication(
            StateSourceKey source,
            SourceDocument document,
            EventCausation causation
        )
        {
            if (source.IsDefault)
            {
                throw new ArgumentException(
                    "Publication requires a non-default source key.",
                    nameof(source)
                );
            }

            Source = source;
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Causation = causation;
        }

        public StateSourceKey Source { get; }

        public SourceDocument Document { get; }

        public EventCausation Causation { get; }
    }

    public enum PublicationAnswer
    {
        Accepted,
        Refused,
    }
}
