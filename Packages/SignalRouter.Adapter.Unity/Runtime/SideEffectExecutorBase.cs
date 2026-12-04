using System;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Unity
{
    public abstract class SideEffectExecutorBase : ISideEffectExecutor, IUnityEffectFrameHooks
    {
        private ISideEffectCompletionSink _sink;

        protected ISideEffectCompletionSink CompletionSink => _sink ?? throw new InvalidOperationException("The executor is not attached.");

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public virtual void Detach() => _sink = null;

        public abstract SideEffectResolution Execute(SideEffectRequest request);

        public virtual void RequestCancel(OperationId operationId) { }

        public virtual void OnFrameBegin() { }

        public virtual void OnPhaseCompleted(FramePhase phase) { }

        protected void ReportSucceeded(OperationId operationId, string profile, CompletionEvidenceKind kind, string profileVersion = ContractGrammar.DefaultVersion)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Succeeded(new CompletionEvidence(profile, kind, default, profileVersion))));
        }

        protected void ReportFaulted(OperationId operationId, OutcomeReason code)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Faulted(code)));
        }

        protected void ReportCancelled(OperationId operationId, CancellationPhase phase, string disposition)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Cancelled(phase, disposition)));
        }
    }
}
