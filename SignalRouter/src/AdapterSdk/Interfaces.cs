using System;
using SignalRouter.Contracts;

namespace SignalRouter.AdapterSdk
{
    // スレッドの契約はメンバーごとに宣言します。SDK が同期コンテキストを
    // 前提にすることはありません。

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

    public interface IEffectExecutor
    {
        void Attach(IEffectCompletionSink sink);

        void Detach();

        EffectAdoption Execute(EffectRequest request);

        void RequestCancel(EffectPermitToken permit);
    }

    public interface IPumpHost
    {
        void Attach(IPumpable kernel);

        void Detach();
    }

    public interface IBootstrapRegistry
    {
        NodeRef RegisterNode(NodeRegistration registration);

        void RegisterCapabilityContract(CapabilityContractDescriptor descriptor);

        void RegisterStateSource(StateSourceRegistration registration);

        void RegisterPredicateContract(
            PredicateContractRef contract,
            PredicateDefinition definition
        );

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

        public static RegistrationReceipt Success(NodeRef? node) =>
            new RegistrationReceipt(true, node, null);

        public static RegistrationReceipt Failure(string failureCode) =>
            new RegistrationReceipt(
                false,
                null,
                ContractGrammar.ValidateCode(failureCode, nameof(failureCode))
            );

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

        void UpdateAttributes(
            NodeRef node,
            ValueArray<NodeAttribute> updates,
            IRegistrationObserver? observer
        );

        void SetCapabilityAvailability(
            NodeRef node,
            CapabilityContractRef capability,
            bool available,
            IRegistrationObserver? observer
        );
    }

    public interface IIngressSink
    {
        void Submit(IntentSubmission submission);

        void ReportObservedExternal(ObservedExternalReport report);

        PublicationAnswer PublishSourceDocument(SourcePublication publication);
    }

    public interface IEffectCompletionSink
    {
        void ReportFenceReached(EffectPermitToken permit);

        void ReportCompletion(EffectCompletion completion);
    }

    public interface IPumpable
    {
        PumpReport Pump(PumpBudget budget);
    }
}
