using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity
{
    public abstract class UnityEffectExecutorBase : IEffectExecutor, IUnityEffectFrameHooks
    {
        private IEffectCompletionSink _sink;

        protected IEffectCompletionSink CompletionSink =>
            _sink ?? throw new InvalidOperationException("The executor is not attached.");

        public void Attach(IEffectCompletionSink completionSink) =>
            _sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public virtual void Detach() => _sink = null;

        public abstract EffectAdoption Execute(EffectRequest request);

        public virtual void RequestCancel(EffectPermitToken permit) { }

        public virtual void OnFrameBegin() { }

        public virtual void OnPhaseCompleted(FramePhase phase) { }

        protected void ReportSucceeded(
            EffectPermitToken permit,
            CompletionProfileRef profile,
            CompletionEvidenceKind kind
        )
        {
            CompletionSink.ReportCompletion(
                new EffectCompletion(
                    permit,
                    EffectResolution.Succeeded(new CompletionEvidence(profile, kind, default))
                )
            );
        }

        protected void ReportFaulted(EffectPermitToken permit, FaultCode code)
        {
            CompletionSink.ReportCompletion(
                new EffectCompletion(permit, EffectResolution.Faulted(code))
            );
        }

        protected void ReportCancelled(
            EffectPermitToken permit,
            CancellationPhase phase,
            string disposition
        )
        {
            CompletionSink.ReportCompletion(
                new EffectCompletion(permit, EffectResolution.Cancelled(phase, disposition))
            );
        }
    }
}
