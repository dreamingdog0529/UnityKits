using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceNodeSource : INodeSource
    {
        private NodeId _targetNode;

        public NodeId TargetNode => _targetNode.IsDefault ? throw new InvalidOperationException("The node source is not attached.") : _targetNode;

        public void Attach(IRegistry registry)
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            registry.RegisterCapability(new CapabilityDescriptor(ReferenceWorld.SetLabel, ArgumentSchema.Empty, precondition: null, ReferenceWorld.AppliedProfile, postcondition: null));
            registry.RegisterCapability(new CapabilityDescriptor(ReferenceWorld.SlowSetLabel, ArgumentSchema.Empty, precondition: null, ReferenceWorld.FrameCommittedProfile, postcondition: null));

            _targetNode = registry.RegisterNode(new NodeRegistration(ReferenceWorld.TargetKey, NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("initial"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(ReferenceWorld.SetLabel, initiallyAvailable: true), new CapabilityDeclaration(ReferenceWorld.SlowSetLabel, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { ReferenceWorld.AgentDomain, ReferenceWorld.HumanDomain, ReferenceWorld.RecordDomain }))));

            registry.RegisterStateSource(new StateSourceRegistration(ReferenceWorld.CounterSource, new StateSourceContractDescriptor("tck-counter", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

            registry.RegisterViewContract(new ViewContractDescriptor(ReferenceWorld.RecordView, ViewFamily.Record, ViewContractDescriptor.RootScope, maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        }

        public void Detach()
        {
            _targetNode = default;
        }
    }

    public sealed class ReferenceInvocationSource : IInvocationSource
    {
        private SignalRouterKernel? _kernel;

        private SignalRouterKernel Kernel => _kernel ?? throw new InvalidOperationException("The invocation source is not attached.");

        public void Attach(SignalRouterKernel kernel) => _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));

        public void Detach() => _kernel = null;

        public void SimulateManagedClick(OperationId operationId, ISubmissionObserver observer, Principal principal, Provenance provenance)
        {
            Kernel.Submit(new InvocationRequest(ReferenceWorld.SetLabel, TargetReference.ForKey(ReferenceWorld.TargetKey), InvocationPayload.Empty, new InvocationContext(principal, "physical-input", provenance, Causality.Root()), operationId, observer));
        }

        public void SimulateExternalMutation()
        {
            Kernel.ReportObservedExternal(new ObservedExternalReport(ReferenceWorld.ObservedInputClass, node: null, authorKey: null));
        }

        public PublicationAnswer Publish(SourceDocument document)
        {
            return Kernel.PublishSourceDocument(new SourcePublication(ReferenceWorld.CounterSource, document, EventCausation.None));
        }
    }
}
