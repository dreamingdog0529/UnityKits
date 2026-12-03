using System;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public abstract class UnityExternalSideEffectExecutorBase : IExternalSideEffectExecutor, IUnityEffectFrameHooks
    {
        private ISideEffectCompletionSink _sink;

        protected ISideEffectCompletionSink CompletionSink => _sink ?? throw new InvalidOperationException("The executor is not attached.");

        [SuppressMessage("Naming", "CA1725", Justification = "引数名は具象クラスの公開 API の一部（名前付き引数と ArgumentNullException.ParamName）であり、互換を保つためインターフェース側の名前には合わせない。")]
        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public virtual void Detach() => _sink = null;

        public abstract SideEffectAdoption Execute(SideEffectRequest request);

        public virtual void RequestCancel(SideEffectPermitToken permit) { }

        public virtual void OnFrameBegin() { }

        public virtual void OnPhaseCompleted(FramePhase phase) { }

        protected void ReportSucceeded(SideEffectPermitToken permit, CompletionProfileRef profile, CompletionEvidenceKind kind)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Succeeded(new CompletionEvidence(profile, kind, default))));
        }

        protected void ReportFaulted(SideEffectPermitToken permit, OutcomeReason code)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Faulted(code)));
        }

        protected void ReportCancelled(SideEffectPermitToken permit, CancellationPhase phase, string disposition)
        {
            CompletionSink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Cancelled(phase, disposition)));
        }
    }
}
