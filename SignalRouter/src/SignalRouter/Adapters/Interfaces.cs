using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters
{
    // SDKは同期コンテキストを前提にしない。スレッドの契約はメンバーごとに宣言する

    public interface INodeSource
    {
        void Attach(IBootstrapRegistry bootstrap, INodeRegistry registry);

        void Detach();
    }

    public interface IIngressSource
    {
        void Attach(IIngressSink sink);

        void Detach();
    }

    public interface IExternalSideEffectExecutor
    {
        void Attach(ISideEffectCompletionSink sink);

        void Detach();

        SideEffectAdoption Execute(SideEffectRequest request);

        void RequestCancel(SideEffectPermitToken permit);
    }

    public interface IAdvanceHost
    {
        void Attach(IAdvanceable kernel);

        void Detach();
    }

    public interface IBootstrapRegistry
    {
        NodeRef RegisterNode(NodeRegistration registration);

        void RegisterCapability(CapabilityDescriptor descriptor);

        void RegisterStateSource(StateSourceRegistration registration);

        void RegisterViewContract(ViewContractDescriptor descriptor);
    }

    public sealed class RegistrationReceipt
    {
        private RegistrationReceipt(bool succeeded, NodeRef? node, string? failureCode)
        {
            Succeeded = succeeded;
            Node = node;
            FailureCode = failureCode;
        }

        public static RegistrationReceipt Success(NodeRef? node) => new RegistrationReceipt(true, node, null);

        public static RegistrationReceipt Failure(string failureCode) => new RegistrationReceipt(false, null, ContractGrammar.ValidateCode(failureCode, nameof(failureCode)));

        public bool Succeeded { get; }

        public NodeRef? Node { get; }

        public string? FailureCode { get; }
    }

    public interface IRegistrationObserver
    {
        void OnCompleted(RegistrationReceipt receipt);
    }

    public interface INodeRegistry
    {
        void Register(NodeRegistration registration, IRegistrationObserver? observer);

        void Unregister(NodeRef node, IRegistrationObserver? observer);

        void UpdateAttributes(NodeRef node, ImmutableArray<NodeAttribute> updates, IRegistrationObserver? observer);

        void SetCapabilityAvailability(NodeRef node, CapabilityRef capability, bool available, IRegistrationObserver? observer);
    }

    public interface IIngressSink
    {
        void Submit(IntentSubmission submission);

        void ReportObservedExternal(ObservedExternalReport report);

        PublicationAnswer PublishSourceDocument(SourcePublication publication);
    }

    public interface ISideEffectCompletionSink
    {
        void ReportFenceReached(SideEffectPermitToken permit);

        void ReportCompletion(SideEffectCompletion completion);
    }

    public interface IAdvanceable
    {
        AdvanceReport Advance(AdvanceBudget budget);
    }
}
