using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleNodeSource : UnityNodeSourceBase
    {
        private readonly SampleButtonState _button;
        private NodeRef _buttonNode;

        public SampleNodeSource(SampleButtonState button)
        {
            this._button = button ?? throw new ArgumentNullException(nameof(button));
        }

        public NodeRef ButtonNode =>
            _buttonNode.IsDefault
                ? throw new InvalidOperationException("The node source is not attached.")
                : _buttonNode;

        protected override void RegisterBootstrap(IBootstrapRegistry bootstrap)
        {
            bootstrap.RegisterCapabilityContract(UiCapabilities.InvokeDescriptor());
            bootstrap.RegisterCapabilityContract(UiCapabilities.SetValueDescriptor());
            bootstrap.RegisterCapabilityContract(UiCapabilities.CloseDescriptor());
            bootstrap.RegisterCapabilityContract(
                new CapabilityContractDescriptor(
                    SampleWorld.SlowInvoke,
                    ArgumentSchema.Empty,
                    precondition: null,
                    UiCapabilities.FrameCommittedProfile,
                    postcondition: null
                )
            );

            _buttonNode = bootstrap.RegisterNode(
                new NodeRegistration(
                    SampleWorld.ButtonKey,
                    NodeRole.Button,
                    parent: null,
                    ValueArray<NodeAttribute>.From(
                        new[]
                        {
                            new NodeAttribute(
                                "label",
                                FieldValue.Of(_button.Label),
                                Sensitivity.Standard
                            ),
                            new NodeAttribute("closed", FieldValue.Of(false), Sensitivity.Standard),
                        }
                    ),
                    ValueArray<CapabilityDeclaration>.From(
                        new[]
                        {
                            new CapabilityDeclaration(
                                UiCapabilities.Invoke,
                                initiallyAvailable: true
                            ),
                            new CapabilityDeclaration(
                                UiCapabilities.SetValue,
                                initiallyAvailable: true
                            ),
                            new CapabilityDeclaration(
                                UiCapabilities.Close,
                                initiallyAvailable: true
                            ),
                            new CapabilityDeclaration(
                                SampleWorld.SlowInvoke,
                                initiallyAvailable: true
                            ),
                        }
                    ),
                    new ExposurePolicy(
                        ValueArray<SecurityDomainId>.From(
                            new[]
                            {
                                SampleWorld.AgentDomain,
                                SampleWorld.HumanDomain,
                                SampleWorld.RecordDomain,
                            }
                        )
                    )
                )
            );

            bootstrap.RegisterStateSource(
                new StateSourceRegistration(
                    SampleWorld.CounterSource,
                    new StateSourceContractDescriptor(
                        new StateSourceContractRef(
                            new StateSourceContractId("sample-counter"),
                            UiCapabilities.ContractVersion10
                        ),
                        ValueArray<SourceFieldSchema>.From(
                            new[]
                            {
                                new SourceFieldSchema(
                                    "count",
                                    FieldType.Integer,
                                    Sensitivity.Standard
                                ),
                            }
                        ),
                        agentVisible: true,
                        recordVisible: true,
                        maxDocumentBytes: 4096
                    ),
                    StateSourceClass.RevisionBound
                )
            );

            bootstrap.RegisterPredicateContract(
                SampleWorld.CountAtLeastOne,
                SampleWorld.CountPredicate(1)
            );
            bootstrap.RegisterPredicateContract(
                SampleWorld.CountAtLeastTwo,
                SampleWorld.CountPredicate(2)
            );

            bootstrap.RegisterViewContract(
                new ViewContractDescriptor(
                    SampleWorld.RecordView,
                    ViewFamily.Record,
                    "root",
                    maxNodes: 256,
                    maxFieldBytes: 4096,
                    includeKeylessNodes: false
                )
            );
        }

        public override void Detach()
        {
            base.Detach();
            _buttonNode = default;
        }
    }

    public sealed class SampleIngress : UnityIngressSourceBase
    {
        public void SimulateManagedClick(
            RequestId request,
            ISubmissionObserver observer,
            Principal principal,
            Provenance provenance
        )
        {
            Submit(
                new IntentSubmission(
                    request,
                    UiCapabilities.Invoke,
                    TargetReference.ForKey(SampleWorld.ButtonKey),
                    InvocationPayload.Empty,
                    new IdentityEnvelope(
                        principal,
                        IngressPath.PhysicalInput,
                        provenance,
                        Causality.Root()
                    ),
                    observer
                )
            );
        }

        public void SimulateExternalMutation()
        {
            ReportObservedExternal(
                new ObservedExternalReport(
                    SampleWorld.ObservedInputClass,
                    node: null,
                    authorKey: null
                )
            );
        }

        public PublicationAnswer Publish(SourceDocument document)
        {
            return Publish(
                new SourcePublication(SampleWorld.CounterSource, document, EventCausation.None)
            );
        }
    }
}
