using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Adapters
{
    // SDKは同期コンテキストを前提にしない。スレッドの契約はメンバーごとに宣言する

    public interface INodeSource
    {
        void Attach(IRegistry registry);

        void Detach();
    }

    public interface IInvocationSource
    {
        void Attach(SignalRouterKernel kernel);

        void Detach();
    }

    public interface ISideEffectExecutor
    {
        void Attach(ISideEffectCompletionSink sink);

        void Detach();

        SideEffectResolution Execute(SideEffectRequest request);

        void RequestCancel(OperationId operationId);
    }

    public interface IAdvanceHost
    {
        void Attach(IAdvanceable kernel);

        void Detach();
    }

    public sealed class RegistrationReceipt
    {
        private RegistrationReceipt(bool succeeded, NodeId? node, string? failureCode)
        {
            Succeeded = succeeded;
            Node = node;
            FailureCode = failureCode;
        }

        public static RegistrationReceipt Success(NodeId? node) => new RegistrationReceipt(true, node, null);

        public static RegistrationReceipt Failure(string failureCode) => new RegistrationReceipt(false, null, ContractGrammar.ValidateCode(failureCode, nameof(failureCode)));

        public bool Succeeded { get; }

        public NodeId? Node { get; }

        public string? FailureCode { get; }
    }

    public interface IRegistrationObserver
    {
        void OnCompleted(RegistrationReceipt receipt);
    }

    public interface ISideEffectCompletionSink
    {
        void ReportFenceReached(OperationId operationId);

        void ReportCompletion(SideEffectCompletion completion);
    }

    public interface IAdvanceable
    {
        AdvanceReport Advance(AdvanceBudget budget = default);
    }
}
