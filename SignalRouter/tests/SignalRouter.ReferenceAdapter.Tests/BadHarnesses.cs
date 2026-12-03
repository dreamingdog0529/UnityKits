using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.ReferenceAdapter.Tests;

// わざと適合していない世界は、義務をちょうど1つだけ破る形にする。参照アダプターの合格を信じる前に、このスイートがちゃんと失敗できることを証明するため
internal static class BadHarnesses
{
    internal sealed class DuplicatingCompletionExecutor : IExternalSideEffectExecutor
    {
        private readonly IExternalSideEffectExecutor _inner;

        internal DuplicatingCompletionExecutor(IExternalSideEffectExecutor inner) => this._inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(new DuplicatingSink(sink));

        public void Detach() => _inner.Detach();

        public SideEffectAdoption Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(SideEffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class DuplicatingSink : ISideEffectCompletionSink
        {
            private readonly ISideEffectCompletionSink _inner;

            internal DuplicatingSink(ISideEffectCompletionSink inner) => this._inner = inner;

            public void ReportFenceReached(SideEffectPermitToken permit) => _inner.ReportFenceReached(permit);

            public void ReportCompletion(SideEffectCompletion completion)
            {
                _inner.ReportCompletion(completion);
                _inner.ReportCompletion(completion);
            }
        }
    }

    internal sealed class NeverCompletingExecutor : IExternalSideEffectExecutor
    {
        private readonly IExternalSideEffectExecutor _inner;

        internal NeverCompletingExecutor(IExternalSideEffectExecutor inner) => this._inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(DiscardingSink._instance);

        public void Detach() => _inner.Detach();

        public SideEffectAdoption Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(SideEffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class DiscardingSink : ISideEffectCompletionSink
        {
            internal static readonly DiscardingSink _instance = new();

            public void ReportFenceReached(SideEffectPermitToken permit) { }

            public void ReportCompletion(SideEffectCompletion completion) { }
        }
    }

    internal sealed class ThrowingExecutor : IExternalSideEffectExecutor
    {
        private readonly IExternalSideEffectExecutor _inner;

        internal ThrowingExecutor(IExternalSideEffectExecutor inner) => this._inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(sink);

        public void Detach() => _inner.Detach();

        public SideEffectAdoption Execute(SideEffectRequest request) => throw new System.InvalidOperationException("engine call exploded");

        public void RequestCancel(SideEffectPermitToken permit) => _inner.RequestCancel(permit);
    }

    internal sealed class WrongEvidenceExecutor : IExternalSideEffectExecutor
    {
        private readonly IExternalSideEffectExecutor _inner;

        internal WrongEvidenceExecutor(IExternalSideEffectExecutor inner) => this._inner = inner;

        public void Attach(ISideEffectCompletionSink sink) => _inner.Attach(new RewritingSink(sink));

        public void Detach() => _inner.Detach();

        public SideEffectAdoption Execute(SideEffectRequest request) => _inner.Execute(request);

        public void RequestCancel(SideEffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class RewritingSink : ISideEffectCompletionSink
        {
            private static readonly CompletionProfileRef _unbound = new(new CompletionProfileId("AdapterAcknowledged"), new ContractVersion(1, 0));

            private readonly ISideEffectCompletionSink _inner;

            internal RewritingSink(ISideEffectCompletionSink inner) => this._inner = inner;

            public void ReportFenceReached(SideEffectPermitToken permit) => _inner.ReportFenceReached(permit);

            public void ReportCompletion(SideEffectCompletion completion)
            {
                if (completion.Resolution.Kind != SideEffectResolutionKind.Succeeded)
                {
                    _inner.ReportCompletion(completion);
                    return;
                }

                _inner.ReportCompletion(new SideEffectCompletion(completion.Permit, SideEffectResolution.Succeeded(new CompletionEvidence(_unbound, CompletionEvidenceKind.AdapterAcknowledged, default)), completion.Continuations));
            }
        }
    }

    internal abstract class DelegatingHarness : ITckHarness
    {
        private readonly ITckHarness _inner;

        protected DelegatingHarness(ITckHarness inner) => this._inner = inner;

        protected ITckHarness Inner => _inner;

        public KernelRuntime Runtime => _inner.Runtime;

        public AdapterDescriptor Descriptor => _inner.Descriptor;

        public Principal AgentPrincipal => _inner.AgentPrincipal;

        public Principal HumanPrincipal => _inner.HumanPrincipal;

        public SecurityDomainId AgentDomain => _inner.AgentDomain;

        public AuthorKey VisibleTargetKey => _inner.VisibleTargetKey;

        public CapabilityRef MutatingCapability => _inner.MutatingCapability;

        public CapabilityRef SlowCapability => _inner.SlowCapability;

        public StateSourceKey RevisionBoundSource => _inner.RevisionBoundSource;

        public RecordedPredicateRef CountAtLeastOne => _inner.CountAtLeastOne;

        public RecordedPredicateRef CountAtLeastTwo => _inner.CountAtLeastTwo;

        public LogicalTime LogicalNow => _inner.LogicalNow;

        public virtual void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman) => _inner.SimulateManagedInput(request, observer, asHuman);

        public virtual void SimulateExternalMutation() => _inner.SimulateExternalMutation();

        public virtual PublicationAnswer PublishCount(long count) => _inner.PublishCount(count);

        public virtual PublicationAnswer PublishUndeclaredField() => _inner.PublishUndeclaredField();

        public int DriveFrames(int frames) => _inner.DriveFrames(frames);

        public ReplayComparisonProfile RecordingProfile => _inner.RecordingProfile;

        public byte[] RedactionKey => _inner.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateRef predicate) => _inner.DefinitionOf(predicate);

        public byte[] ReadArtifact(OperationId recording) => _inner.ReadArtifact(recording);

        public IReplayEnvironmentFactory ReplayEnvironments => _inner.ReplayEnvironments;

        public void TearDown() => _inner.TearDown();
    }

    internal sealed class MisclassifyingHarness : DelegatingHarness
    {
        internal MisclassifyingHarness(ITckHarness inner)
            : base(inner) { }

        public override void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman) => Inner.SimulateExternalMutation();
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
            this._inner = inner;
            this._wrap = wrap;
        }

        public ITckHarness Create() => _wrap(_inner.Create());
    }
}
