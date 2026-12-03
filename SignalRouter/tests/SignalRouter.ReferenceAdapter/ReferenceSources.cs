using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceNodeSource : INodeSource
    {
        private NodeRef _targetNode;

        public NodeRef TargetNode => _targetNode.IsDefault ? throw new InvalidOperationException("The node source is not attached.") : _targetNode;

        public void Attach(IBootstrapRegistry bootstrap, INodeRegistry registry)
        {
            bootstrap.RegisterCapability(new CapabilityDescriptor(ReferenceWorld.SetLabel, ArgumentSchema.Empty, precondition: null, ReferenceWorld.AppliedProfile, postcondition: null));
            bootstrap.RegisterCapability(new CapabilityDescriptor(ReferenceWorld.SlowSetLabel, ArgumentSchema.Empty, precondition: null, ReferenceWorld.FrameCommittedProfile, postcondition: null));

            _targetNode = bootstrap.RegisterNode(new NodeRegistration(ReferenceWorld.TargetKey, NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("initial"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(ReferenceWorld.SetLabel, initiallyAvailable: true), new CapabilityDeclaration(ReferenceWorld.SlowSetLabel, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { ReferenceWorld.AgentDomain, ReferenceWorld.HumanDomain, ReferenceWorld.RecordDomain }))));

            bootstrap.RegisterStateSource(new StateSourceRegistration(ReferenceWorld.CounterSource, new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("tck-counter"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

            bootstrap.RegisterViewContract(new ViewContractDescriptor(ReferenceWorld.RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        }

        public void Detach()
        {
            _targetNode = default;
        }
    }

    public sealed class ReferenceIngress : IIngressSource
    {
        private IIngressSink? _sink;

        private IIngressSink Sink => _sink ?? throw new InvalidOperationException("The ingress is not attached.");

        public void Attach(IIngressSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        public void Detach() => _sink = null;

        public void SimulateManagedClick(RequestId request, ISubmissionObserver observer, Principal principal, Provenance provenance)
        {
            Sink.Submit(new IntentSubmission(request, ReferenceWorld.SetLabel, TargetReference.ForKey(ReferenceWorld.TargetKey), InvocationPayload.Empty, new IdentityEnvelope(principal, IngressPath.PhysicalInput, provenance, Causality.Root()), observer));
        }

        public void SimulateExternalMutation()
        {
            Sink.ReportObservedExternal(new ObservedExternalReport(ReferenceWorld.ObservedInputClass, node: null, authorKey: null));
        }

        public PublicationAnswer Publish(SourceDocument document)
        {
            return Sink.PublishSourceDocument(new SourcePublication(ReferenceWorld.CounterSource, document, EventCausation.None));
        }
    }
}
