using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.ReferenceAdapter.Tests;

// わざと適合していない世界は、義務をちょうど1つだけ破る形にする。参照アダプターの合格を信じる前に、このスイートがちゃんと失敗できることを証明するため
internal static class BadHarnesses
{
    internal sealed class DuplicatingCompletionExecutor : ISideEffectExecutor
    {
        private readonly ISideEffectExecutor _inner;

        internal DuplicatingCompletionExecutor(ISideEffectExecutor inner) => _inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(new DuplicatingSink(sink));

        public void Detach() => _inner.Detach();

        public SideEffectResolution Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(OperationId operationId) => _inner.RequestCancel(operationId);

        private sealed class DuplicatingSink : ISideEffectCompletionSink
        {
            private readonly ISideEffectCompletionSink _inner;

            internal DuplicatingSink(ISideEffectCompletionSink inner) => _inner = inner;

            public void ReportFenceReached(OperationId operationId) => _inner.ReportFenceReached(operationId);

            public void ReportCompletion(SideEffectCompletion completion)
            {
                _inner.ReportCompletion(completion);
                _inner.ReportCompletion(completion);
            }
        }
    }

    internal sealed class NeverCompletingExecutor : ISideEffectExecutor
    {
        private readonly ISideEffectExecutor _inner;

        internal NeverCompletingExecutor(ISideEffectExecutor inner) => _inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(DiscardingSink._instance);

        public void Detach() => _inner.Detach();

        public SideEffectResolution Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(OperationId operationId) => _inner.RequestCancel(operationId);

        private sealed class DiscardingSink : ISideEffectCompletionSink
        {
            internal static readonly DiscardingSink _instance = new();

            public void ReportFenceReached(OperationId operationId) { }

            public void ReportCompletion(SideEffectCompletion completion) { }
        }
    }

    internal sealed class ThrowingExecutor : ISideEffectExecutor
    {
        private readonly ISideEffectExecutor _inner;

        internal ThrowingExecutor(ISideEffectExecutor inner) => _inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(sink);

        public void Detach() => _inner.Detach();

        public SideEffectResolution Execute(SideEffectRequest request) => throw new System.InvalidOperationException("engine call exploded");

        public void RequestCancel(OperationId operationId) => _inner.RequestCancel(operationId);
    }

    internal sealed class WrongEvidenceExecutor : ISideEffectExecutor
    {
        private readonly ISideEffectExecutor _inner;

        internal WrongEvidenceExecutor(ISideEffectExecutor inner) => _inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(new RewritingSink(sink));

        public void Detach() => _inner.Detach();

        public SideEffectResolution Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(OperationId operationId) => _inner.RequestCancel(operationId);

        private sealed class RewritingSink : ISideEffectCompletionSink
        {
            private const string UnboundProfile = "AdapterAcknowledged";

            private readonly ISideEffectCompletionSink _inner;

            internal RewritingSink(ISideEffectCompletionSink inner) => _inner = inner;

            public void ReportFenceReached(OperationId operationId) => _inner.ReportFenceReached(operationId);

            public void ReportCompletion(SideEffectCompletion completion)
            {
                if (completion.Resolution.Kind != SideEffectResolutionKind.Succeeded)
                {
                    _inner.ReportCompletion(completion);
                    return;
                }

                _inner.ReportCompletion(new SideEffectCompletion(completion.OperationId, SideEffectResolution.Succeeded(new CompletionEvidence(UnboundProfile, CompletionEvidenceKind.AdapterAcknowledged)), completion.Continuations));
            }
        }
    }

    internal abstract class DelegatingHarness : ITckHarness
    {
        private readonly ITckHarness _inner;

        protected DelegatingHarness(ITckHarness inner) => _inner = inner;

        protected ITckHarness Inner => _inner;

        public SignalRouterKernel Kernel => _inner.Kernel;

        public AdapterDescriptor Descriptor => _inner.Descriptor;

        public Principal AgentPrincipal => _inner.AgentPrincipal;

        public Principal HumanPrincipal => _inner.HumanPrincipal;

        public string AgentDomain => _inner.AgentDomain;

        public string VisibleTargetKey => _inner.VisibleTargetKey;

        public CapabilityId MutatingCapability => _inner.MutatingCapability;

        public CapabilityId SlowCapability => _inner.SlowCapability;

        public string RevisionBoundSource => _inner.RevisionBoundSource;

        public RecordedPredicateDescriptor CountAtLeastOne => _inner.CountAtLeastOne;

        public RecordedPredicateDescriptor CountAtLeastTwo => _inner.CountAtLeastTwo;

        public LogicalTime LogicalNow => _inner.LogicalNow;

        public virtual void SimulateManagedInput(OperationId operationId, ISubmissionObserver observer, bool asHuman) => _inner.SimulateManagedInput(operationId, observer, asHuman);

        public virtual void SimulateExternalMutation() => _inner.SimulateExternalMutation();

        public virtual PublicationAnswer PublishCount(long count) => _inner.PublishCount(count);

        public virtual PublicationAnswer PublishUndeclaredField() => _inner.PublishUndeclaredField();

        public int DriveFrames(int frames) => _inner.DriveFrames(frames);

        public ReplayComparisonProfile RecordingProfile => _inner.RecordingProfile;

        public byte[] RedactionKey => _inner.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateDescriptor predicate) => _inner.DefinitionOf(predicate);

        public byte[] ReadSession(OperationId recording) => _inner.ReadSession(recording);

        public IReplayEnvironmentFactory ReplayEnvironments => _inner.ReplayEnvironments;

        public void TearDown() => _inner.TearDown();
    }

    internal sealed class MisclassifyingHarness : DelegatingHarness
    {
        internal MisclassifyingHarness(ITckHarness inner)
            : base(inner) { }

        public override void SimulateManagedInput(OperationId operationId, ISubmissionObserver observer, bool asHuman) => Inner.SimulateExternalMutation();
    }

    internal sealed class InvalidPublishingHarness : DelegatingHarness
    {
        internal InvalidPublishingHarness(ITckHarness inner)
            : base(inner) { }

        public override PublicationAnswer PublishCount(long count) => Inner.PublishUndeclaredField();
    }

    internal sealed class WrappingFactory : ITckHarnessFactory
    {
        private readonly ITckHarnessFactory _inner;
        private readonly System.Func<ITckHarness, ITckHarness> _wrap;

        internal WrappingFactory(ITckHarnessFactory inner, System.Func<ITckHarness, ITckHarness> wrap)
        {
            _inner = inner;
            _wrap = wrap;
        }

        public ITckHarness Create() => _wrap(_inner.Create());
    }
}
