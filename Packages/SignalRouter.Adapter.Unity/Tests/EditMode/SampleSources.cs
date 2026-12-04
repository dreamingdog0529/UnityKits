using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleNodeSource : NodeSourceBase
    {
        private readonly SampleButtonState _button;
        private NodeId _buttonNode;

        public SampleNodeSource(SampleButtonState button)
        {
            _button = button ?? throw new ArgumentNullException(nameof(button));
        }

        public NodeId ButtonNode => _buttonNode.IsDefault ? throw new InvalidOperationException("The node source is not attached.") : _buttonNode;

        protected override void OnAttached(IRegistry registry)
        {
            registry.RegisterCapability(UiCapabilities.InvokeDescriptor());
            registry.RegisterCapability(UiCapabilities.SetValueDescriptor());
            registry.RegisterCapability(UiCapabilities.CloseDescriptor());
            registry.RegisterCapability(new CapabilityDescriptor(SampleWorld.SlowInvoke, ArgumentSchema.Empty, precondition: null, UiCapabilities.FrameCommittedProfile, postcondition: null));

            _buttonNode = registry.RegisterNode(new NodeRegistration(SampleWorld.ButtonKey, NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(_button.Label), Sensitivity.Standard), new NodeAttribute("closed", FieldValue.Of(false), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(UiCapabilities.Invoke, initiallyAvailable: true), new CapabilityDeclaration(UiCapabilities.SetValue, initiallyAvailable: true), new CapabilityDeclaration(UiCapabilities.Close, initiallyAvailable: true), new CapabilityDeclaration(SampleWorld.SlowInvoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { SampleWorld.AgentDomain, SampleWorld.HumanDomain, SampleWorld.RecordDomain }))));

            registry.RegisterStateSource(new StateSourceRegistration(SampleWorld.CounterSource, new StateSourceContractDescriptor("sample-counter", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

            registry.RegisterViewContract(new ViewContractDescriptor(SampleWorld.RecordView, ViewFamily.Record, ViewContractDescriptor.RootScope, maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        }

        public override void Detach()
        {
            base.Detach();
            _buttonNode = default;
        }
    }

    public sealed class SampleInvocationSource : IInvocationSource
    {
        private SignalRouterKernel _kernel;

        private SignalRouterKernel Kernel => _kernel ?? throw new InvalidOperationException("The invocation source is not attached.");

        public void Attach(SignalRouterKernel kernel) => _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));

        public void Detach() => _kernel = null;

        public void SimulateManagedClick(OperationId operationId, ISubmissionObserver observer, Principal principal, Provenance provenance)
        {
            Kernel.Submit(new InvocationRequest(UiCapabilities.Invoke, TargetReference.ForKey(SampleWorld.ButtonKey), InvocationPayload.Empty, new InvocationContext(principal, "physical-input", provenance, Causality.Root()), operationId, observer));
        }

        public void SimulateExternalMutation()
        {
            Kernel.ReportObservedExternal(new ObservedExternalReport(SampleWorld.ObservedInputClass, node: null, authorKey: null));
        }

        public PublicationAnswer Publish(SourceDocument document)
        {
            return Kernel.PublishSourceDocument(new SourcePublication(SampleWorld.CounterSource, document, EventCausation.None));
        }
    }
}
