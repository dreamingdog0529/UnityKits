using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public abstract class UnityIngressSourceBase : IIngressSource
    {
        private IIngressSink _sink;

        protected IIngressSink Sink => _sink ?? throw new InvalidOperationException("The ingress source is not attached.");

        public void Attach(IIngressSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        public virtual void Detach() => _sink = null;

        protected void Submit(IntentSubmission submission) => Sink.Submit(submission);

        protected void ReportObservedExternal(ObservedExternalReport report) => Sink.ReportObservedExternal(report);

        protected PublicationAnswer Publish(SourcePublication publication) => Sink.PublishSourceDocument(publication);
    }
}
