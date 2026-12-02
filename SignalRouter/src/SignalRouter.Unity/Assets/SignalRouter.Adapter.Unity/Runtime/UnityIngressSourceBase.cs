using System;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public abstract class UnityIngressSourceBase : IIngressSource
    {
        private IIngressSink _sink;

        protected IIngressSink Sink => _sink ?? throw new InvalidOperationException("The ingress source is not attached.");

        [SuppressMessage("Naming", "CA1725", Justification = "引数名は具象クラスの公開 API の一部（名前付き引数と ArgumentNullException.ParamName）であり、互換を保つためインターフェース側の名前には合わせない。")]
        public void Attach(IIngressSink ingressSink) => _sink = ingressSink ?? throw new ArgumentNullException(nameof(ingressSink));

        public virtual void Detach() => _sink = null;

        protected void Submit(IntentSubmission submission) => Sink.Submit(submission);

        protected void ReportObservedExternal(ObservedExternalReport report) => Sink.ReportObservedExternal(report);

        protected PublicationAnswer Publish(SourcePublication publication) => Sink.PublishSourceDocument(publication);
    }
}
