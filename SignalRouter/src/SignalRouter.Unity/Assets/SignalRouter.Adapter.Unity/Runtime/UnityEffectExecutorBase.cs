using System;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public abstract class UnityEffectExecutorBase : IEffectExecutor, IUnityEffectFrameHooks
    {
        private IEffectCompletionSink _sink;

        protected IEffectCompletionSink CompletionSink => _sink ?? throw new InvalidOperationException("The executor is not attached.");

        [SuppressMessage("Naming", "CA1725", Justification = "引数名は具象クラスの公開 API の一部（名前付き引数と ArgumentNullException.ParamName）であり、互換を保つためインターフェース側の名前には合わせない。")]
        public void Attach(IEffectCompletionSink completionSink) => _sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public virtual void Detach() => _sink = null;

        public abstract EffectAdoption Execute(EffectRequest request);

        public virtual void RequestCancel(EffectPermitToken permit) { }

        public virtual void OnFrameBegin() { }

        public virtual void OnPhaseCompleted(FramePhase phase) { }

        protected void ReportSucceeded(EffectPermitToken permit, CompletionProfileRef profile, CompletionEvidenceKind kind)
        {
            CompletionSink.ReportCompletion(new EffectCompletion(permit, EffectResolution.Succeeded(new CompletionEvidence(profile, kind, default))));
        }

        protected void ReportFaulted(EffectPermitToken permit, OutcomeReason code)
        {
            CompletionSink.ReportCompletion(new EffectCompletion(permit, EffectResolution.Faulted(code)));
        }

        protected void ReportCancelled(EffectPermitToken permit, CancellationPhase phase, string disposition)
        {
            CompletionSink.ReportCompletion(new EffectCompletion(permit, EffectResolution.Cancelled(phase, disposition)));
        }
    }
}
