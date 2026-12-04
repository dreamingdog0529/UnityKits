using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceTckHarnessFactory : ITckHarnessFactory
    {
        private readonly Func<ISideEffectExecutor, ISideEffectExecutor>? _decorateExecutor;

        public ReferenceTckHarnessFactory(Func<ISideEffectExecutor, ISideEffectExecutor>? decorateExecutor = null)
        {
            _decorateExecutor = decorateExecutor;
        }

        public ITckHarness Create() => new ReferenceTckHarness(ReferenceAdapterHost.Create(_decorateExecutor));
    }

    public sealed class ReferenceTckHarness : ITckHarness
    {
        private readonly ReferenceAdapterHost _host;

        public ReferenceTckHarness(ReferenceAdapterHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public SignalRouterKernel Kernel => _host.Kernel;

        public AdapterDescriptor Descriptor => ReferenceWorld.Descriptor;

        public Principal AgentPrincipal => ReferenceWorld.Agent;

        public Principal HumanPrincipal => ReferenceWorld.Human;

        public string AgentDomain => ReferenceWorld.AgentDomain;

        public string VisibleTargetKey => ReferenceWorld.TargetKey;

        public CapabilityId MutatingCapability => ReferenceWorld.SetLabel;

        public CapabilityId SlowCapability => ReferenceWorld.SlowSetLabel;

        public string RevisionBoundSource => ReferenceWorld.CounterSource;

        public RecordedPredicateDescriptor CountAtLeastOne => ReferenceWorld.CountAtLeastOne;

        public RecordedPredicateDescriptor CountAtLeastTwo => ReferenceWorld.CountAtLeastTwo;

        public LogicalTime LogicalNow => _host.AdvanceHost.LogicalNow;

        public void SimulateManagedInput(OperationId operationId, ISubmissionObserver observer, bool asHuman)
        {
            _host.InvocationSource.SimulateManagedClick(operationId, observer, asHuman ? ReferenceWorld.Human : ReferenceWorld.Agent, asHuman ? Provenance.HumanDirected : Provenance.Automation);
        }

        public void SimulateExternalMutation() => _host.InvocationSource.SimulateExternalMutation();

        public PublicationAnswer PublishCount(long count)
        {
            return _host.InvocationSource.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })));
        }

        public PublicationAnswer PublishUndeclaredField()
        {
            return _host.InvocationSource.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("undeclared", FieldValue.Of(1L)) })));
        }

        public int DriveFrames(int frames) => _host.AdvanceHost.DriveFrames(frames);

        public ReplayComparisonProfile RecordingProfile => ReferenceWorld.RecordingProfile();

        public byte[] RedactionKey => ReferenceWorld.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateDescriptor predicate)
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

        public byte[] ReadSession(OperationId recording) => _host.SessionStore!.ReadAll(recording.Value, 8L * 1024 * 1024);

        public IReplayEnvironmentFactory ReplayEnvironments { get; } = new ReferenceReplayEnvironmentFactory();

        public void TearDown() => _host.TearDown();
    }
}
