using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceTckHarnessFactory : ITckHarnessFactory
    {
        private readonly Func<IExternalSideEffectExecutor, IExternalSideEffectExecutor>? _decorateExecutor;

        public ReferenceTckHarnessFactory(Func<IExternalSideEffectExecutor, IExternalSideEffectExecutor>? decorateExecutor = null)
        {
            this._decorateExecutor = decorateExecutor;
        }

        public ITckHarness Create() => new ReferenceTckHarness(ReferenceAdapterHost.Create(_decorateExecutor));
    }

    public sealed class ReferenceTckHarness : ITckHarness
    {
        private readonly ReferenceAdapterHost _host;

        public ReferenceTckHarness(ReferenceAdapterHost host)
        {
            this._host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public KernelRuntime Runtime => _host.Runtime;

        public AdapterDescriptor Descriptor => ReferenceWorld.Descriptor;

        public Principal AgentPrincipal => ReferenceWorld.Agent;

        public Principal HumanPrincipal => ReferenceWorld.Human;

        public SecurityDomainId AgentDomain => ReferenceWorld.AgentDomain;

        public AuthorKey VisibleTargetKey => ReferenceWorld.TargetKey;

        public CapabilityRef MutatingCapability => ReferenceWorld.SetLabel;

        public CapabilityRef SlowCapability => ReferenceWorld.SlowSetLabel;

        public StateSourceKey RevisionBoundSource => ReferenceWorld.CounterSource;

        public RecordedPredicateRef CountAtLeastOne => ReferenceWorld.CountAtLeastOne;

        public RecordedPredicateRef CountAtLeastTwo => ReferenceWorld.CountAtLeastTwo;

        public LogicalTime LogicalNow => _host.AdvanceHost.LogicalNow;

        public void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman)
        {
            _host.Ingress.SimulateManagedClick(request, observer, asHuman ? ReferenceWorld.Human : ReferenceWorld.Agent, asHuman ? Provenance.HumanDirected : Provenance.Automation);
        }

        public void SimulateExternalMutation() => _host.Ingress.SimulateExternalMutation();

        public PublicationAnswer PublishCount(long count)
        {
            return _host.Ingress.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })));
        }

        public PublicationAnswer PublishUndeclaredField()
        {
            return _host.Ingress.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("undeclared", FieldValue.Of(1L)) })));
        }

        public int DriveFrames(int frames) => _host.AdvanceHost.DriveFrames(frames);

        public ReplayComparisonProfile RecordingProfile => ReferenceWorld.RecordingProfile();

        public byte[] RedactionKey => ReferenceWorld.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateRef predicate)
        {
            if (predicate.Equals(ReferenceWorld.CountAtLeastOne))
            {
                return ReferenceWorld.CountPredicate(1);
            }

            if (predicate.Equals(ReferenceWorld.CountAtLeastTwo))
            {
                return ReferenceWorld.CountPredicate(2);
            }

            throw new ArgumentException("Not a registered reference predicate: " + predicate, nameof(predicate));
        }

        public byte[] ReadArtifact(OperationId recording) => _host.ArtifactStore!.ReadAll(recording.Value, 8L * 1024 * 1024);

        public IReplayEnvironmentFactory ReplayEnvironments { get; } = new ReferenceReplayEnvironmentFactory();

        public void TearDown() => _host.TearDown();
    }
}
