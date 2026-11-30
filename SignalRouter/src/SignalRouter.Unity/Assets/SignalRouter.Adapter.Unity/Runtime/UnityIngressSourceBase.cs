using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public abstract class UnityIngressSourceBase : IIngressSource
    {
        private IIngressSink sink;

        protected IIngressSink Sink =>
            sink ?? throw new InvalidOperationException("The ingress source is not attached.");

        public void Attach(IIngressSink ingressSink) =>
            sink = ingressSink ?? throw new ArgumentNullException(nameof(ingressSink));

        public virtual void Detach() => sink = null;

        protected void Submit(IntentSubmission submission) => Sink.Submit(submission);

        protected void ReportObservedExternal(ObservedExternalReport report) =>
            Sink.ReportObservedExternal(report);

        protected PublicationAnswer Publish(SourcePublication publication) =>
            Sink.PublishSourceDocument(publication);
    }
}
