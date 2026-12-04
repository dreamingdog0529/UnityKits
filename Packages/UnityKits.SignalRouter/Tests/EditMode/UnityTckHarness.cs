using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class UnityTckHarnessFactory : ITckHarnessFactory
    {
        public ITckHarness Create()
        {
            return new UnityTckHarness(SampleWorldInstance.Create());
        }
    }

    public sealed class UnityTckHarness : ITckHarness
    {
        private readonly SampleWorldInstance _world;

        public UnityTckHarness(SampleWorldInstance world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        public SignalRouterKernel Kernel => _world.Kernel;

        public AdapterDescriptor Descriptor => SampleWorld.Descriptor;

        public Principal AgentPrincipal => SampleWorld.Agent;

        public Principal HumanPrincipal => SampleWorld.Human;

        public string AgentDomain => SampleWorld.AgentDomain;

        public string VisibleTargetKey => SampleWorld.ButtonKey;

        public CapabilityId MutatingCapability => UiCapabilities.Invoke;

        public CapabilityId SlowCapability => SampleWorld.SlowInvoke;

        public string RevisionBoundSource => SampleWorld.CounterSource;

        public RecordedPredicateDescriptor CountAtLeastOne => SampleWorld.CountAtLeastOne;

        public RecordedPredicateDescriptor CountAtLeastTwo => SampleWorld.CountAtLeastTwo;

        public LogicalTime LogicalNow => _world.AdvanceHost.LogicalNow;

        public void SimulateManagedInput(OperationId operationId, ISubmissionObserver observer, bool asHuman)
        {
            _world.Ingress.SimulateManagedClick(operationId, observer, asHuman ? SampleWorld.Human : SampleWorld.Agent, asHuman ? Provenance.HumanDirected : Provenance.Automation);
        }

        public void SimulateExternalMutation() => _world.Ingress.SimulateExternalMutation();

        public PublicationAnswer PublishCount(long count)
        {
            return _world.Ingress.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })));
        }

        public PublicationAnswer PublishUndeclaredField()
        {
            return _world.Ingress.Publish(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("undeclared", FieldValue.Of(1L)) })));
        }

        public int DriveFrames(int frames)
        {
            if (frames < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "Frames must not be negative.");
            }

            for (var i = 0; i < frames; i++)
            {
                _world.AdvanceHost.DriveFrame();
            }

            return frames;
        }

        public ReplayComparisonProfile RecordingProfile => SampleWorld.RecordingProfile();

        public byte[] RedactionKey => SampleWorld.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateDescriptor predicate)
        {
            if (predicate.Equals(SampleWorld.CountAtLeastOne))
            {
                return SampleWorld.CountPredicate(1);
            }

            if (predicate.Equals(SampleWorld.CountAtLeastTwo))
            {
                return SampleWorld.CountPredicate(2);
            }

            throw new ArgumentException("Not a registered sample predicate: " + predicate, nameof(predicate));
        }

        public byte[] ReadSession(OperationId recording) => _world.SessionStore.ReadAll(recording.Value, 8L * 1024 * 1024);

        public IReplayEnvironmentFactory ReplayEnvironments { get; } = new UnityReplayEnvironmentFactory();

        public void TearDown() => _world.TearDown();
    }

    public sealed class UnityReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder recorder)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (recorder == null)
            {
                throw new ArgumentNullException(nameof(recorder));
            }

            return new UnityReplayEnvironment(SampleWorldInstance.Create(recorder: recorder));
        }

        private sealed class UnityReplayEnvironment : IReplayEnvironment
        {
            private readonly SampleWorldInstance _world;

            internal UnityReplayEnvironment(SampleWorldInstance world)
            {
                _world = world;
            }

            public SignalRouterKernel Kernel => _world.Kernel;

            public bool Advance()
            {
                _world.AdvanceHost.DriveFrame();
                return _world.AdvanceHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _world.Kernel.Advance(new AdvanceBudget(1, long.MaxValue, _world.AdvanceHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _world.TearDown();
        }
    }
}
