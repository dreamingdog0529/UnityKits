using System;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter
{
    public sealed class InvocationRequest
    {
        public InvocationRequest(CapabilityId capability, TargetReference target, InvocationPayload? payload = null, InvocationContext? context = null, OperationId? operationId = null, ISubmissionObserver? observer = null)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("InvocationRequest requires a non-default capability.", nameof(capability));
            }

            if (target.IsDefault)
            {
                throw new ArgumentException("InvocationRequest requires a non-default target.", nameof(target));
            }

            if (operationId.HasValue && operationId.Value.IsDefault)
            {
                throw new ArgumentException("A present OperationId must be non-default.", nameof(operationId));
            }

            OperationId = operationId;
            Capability = capability;
            Target = target;
            Payload = payload ?? InvocationPayload.Empty;
            Context = context ?? InvocationContext.Default;
            Observer = observer;
        }

        public InvocationRequest(NodeId nodeId, CapabilityId capability, InvocationPayload? payload = null, InvocationContext? context = null, OperationId? operationId = null, ISubmissionObserver? observer = null)
            : this(capability, TargetReference.ForNode(nodeId), payload, context, operationId, observer) { }

        public OperationId? OperationId { get; }

        public CapabilityId Capability { get; }

        public TargetReference Target { get; }

        public InvocationPayload Payload { get; }

        public InvocationContext Context { get; }

        public ISubmissionObserver? Observer { get; }

        internal InvocationRequest WithOperationId(OperationId operationId) => OperationId.HasValue ? this : new InvocationRequest(Capability, Target, Payload, Context, operationId, Observer);
    }
}
