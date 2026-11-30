using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Tck;

namespace SignalRouter.ReferenceAdapter.Tests;

/// <summary>
/// わざと適合していない世界たちです（計画の「悪いハーネスを先に」という決まり）。どれも、
/// 適合している参照アダプターを包んで、義務をちょうど1つだけ破ります。そうすることで、
/// 参照アダプターの合格を信じる前に、このスイートがちゃんと失敗できること自体を証明します。
///
/// </summary>
internal static class BadHarnesses
{
    internal sealed class DuplicatingCompletionExecutor : IEffectExecutor
    {
        private readonly IEffectExecutor _inner;

        internal DuplicatingCompletionExecutor(IEffectExecutor inner) => this._inner = inner;

        public void Attach(IEffectCompletionSink sink) => _inner.Attach(new DuplicatingSink(sink));

        public void Detach() => _inner.Detach();

        public EffectAdoption Execute(EffectRequest request) => _inner.Execute(request);

        public void RequestCancel(EffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class DuplicatingSink : IEffectCompletionSink
        {
            private readonly IEffectCompletionSink _inner;

            internal DuplicatingSink(IEffectCompletionSink inner) => this._inner = inner;

            public void ReportFenceReached(EffectPermitToken permit) =>
                _inner.ReportFenceReached(permit);

            public void ReportCompletion(EffectCompletion completion)
            {
                _inner.ReportCompletion(completion);
                _inner.ReportCompletion(completion);
            }
        }
    }

    internal sealed class NeverCompletingExecutor : IEffectExecutor
    {
        private readonly IEffectExecutor _inner;

        internal NeverCompletingExecutor(IEffectExecutor inner) => this._inner = inner;

        public void Attach(IEffectCompletionSink sink) => _inner.Attach(DiscardingSink._instance);

        public void Detach() => _inner.Detach();

        public EffectAdoption Execute(EffectRequest request) => _inner.Execute(request);

        public void RequestCancel(EffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class DiscardingSink : IEffectCompletionSink
        {
            internal static readonly DiscardingSink _instance = new();

            public void ReportFenceReached(EffectPermitToken permit) { }

            public void ReportCompletion(EffectCompletion completion) { }
        }
    }

    internal sealed class ThrowingExecutor : IEffectExecutor
    {
        private readonly IEffectExecutor _inner;

        internal ThrowingExecutor(IEffectExecutor inner) => this._inner = inner;

        public void Attach(IEffectCompletionSink sink) => _inner.Attach(sink);

        public void Detach() => _inner.Detach();

        public EffectAdoption Execute(EffectRequest request) =>
            throw new System.InvalidOperationException("engine call exploded");

        public void RequestCancel(EffectPermitToken permit) => _inner.RequestCancel(permit);
    }

    internal sealed class WrongEvidenceExecutor : IEffectExecutor
    {
        private readonly IEffectExecutor _inner;

        internal WrongEvidenceExecutor(IEffectExecutor inner) => this._inner = inner;

        public void Attach(IEffectCompletionSink sink) => _inner.Attach(new RewritingSink(sink));

        public void Detach() => _inner.Detach();

        public EffectAdoption Execute(EffectRequest request) => _inner.Execute(request);

        public void RequestCancel(EffectPermitToken permit) => _inner.RequestCancel(permit);

        private sealed class RewritingSink : IEffectCompletionSink
        {
            private static readonly CompletionProfileRef _unbound = new(
                new CompletionProfileId("AdapterAcknowledged"),
                new ContractVersion(1, 0)
            );

            private readonly IEffectCompletionSink _inner;

            internal RewritingSink(IEffectCompletionSink inner) => this._inner = inner;

            public void ReportFenceReached(EffectPermitToken permit) =>
                _inner.ReportFenceReached(permit);

            public void ReportCompletion(EffectCompletion completion)
            {
                if (completion.Resolution.Kind != EffectResolutionKind.Succeeded)
                {
                    _inner.ReportCompletion(completion);
                    return;
                }

                _inner.ReportCompletion(
                    new EffectCompletion(
                        completion.Permit,
                        EffectResolution.Succeeded(
                            new CompletionEvidence(
                                _unbound,
                                CompletionEvidenceKind.AdapterAcknowledged,
                                default
                            )
                        ),
                        completion.Continuations
                    )
                );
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

        public CapabilityContractRef MutatingCapability => _inner.MutatingCapability;

        public CapabilityContractRef SlowCapability => _inner.SlowCapability;

        public StateSourceKey RevisionBoundSource => _inner.RevisionBoundSource;

        public PredicateContractRef CountAtLeastOne => _inner.CountAtLeastOne;

        public PredicateContractRef CountAtLeastTwo => _inner.CountAtLeastTwo;

        public LogicalTime LogicalNow => _inner.LogicalNow;

        public virtual void SimulateManagedInput(
            RequestId request,
            ISubmissionObserver observer,
            bool asHuman
        ) => _inner.SimulateManagedInput(request, observer, asHuman);

        public virtual void SimulateExternalMutation() => _inner.SimulateExternalMutation();

        public virtual PublicationAnswer PublishCount(long count) => _inner.PublishCount(count);

        public virtual PublicationAnswer PublishUndeclaredField() =>
            _inner.PublishUndeclaredField();

        public int DriveFrames(int frames) => _inner.DriveFrames(frames);

        public Contracts.ReplayComparisonProfile RecordingProfile => _inner.RecordingProfile;

        public byte[] RedactionKey => _inner.RedactionKey;

        public Contracts.PredicateDefinition DefinitionOf(
            Contracts.PredicateContractRef predicate
        ) => _inner.DefinitionOf(predicate);

        public byte[] ReadArtifact(Contracts.OperationId recording) =>
            _inner.ReadArtifact(recording);

        public Replay.IReplayEnvironmentFactory ReplayEnvironments => _inner.ReplayEnvironments;

        public void TearDown() => _inner.TearDown();
    }

    internal sealed class MisclassifyingHarness : DelegatingHarness
    {
        internal MisclassifyingHarness(ITckHarness inner)
            : base(inner) { }

        public override void SimulateManagedInput(
            RequestId request,
            ISubmissionObserver observer,
            bool asHuman
        ) => Inner.SimulateExternalMutation();
    }

    internal sealed class InvalidPublishingHarness : DelegatingHarness
    {
        internal InvalidPublishingHarness(ITckHarness inner)
            : base(inner) { }

        public override PublicationAnswer PublishCount(long count) =>
            Inner.PublishUndeclaredField();
    }

    internal sealed class WrappingFactory : ITckHarnessFactory
    {
        private readonly ITckHarnessFactory _inner;
        private readonly System.Func<ITckHarness, ITckHarness> _wrap;

        internal WrappingFactory(
            ITckHarnessFactory inner,
            System.Func<ITckHarness, ITckHarness> wrap
        )
        {
            this._inner = inner;
            this._wrap = wrap;
        }

        public ITckHarness Create() => _wrap(_inner.Create());
    }
}
