using System;
using System.Collections.Immutable;
using System.IO;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Codec.Recording;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;
using UnityKits.SignalRouter.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class UnityTckHarnessFactory : ITckHarnessFactory
    {
        public ITckHarness Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "signalrouter-adapter-unity", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new UnityTckHarness(SampleWorldInstance.Create(store: new FileArtifactStore(root)));
        }
    }

    public sealed class UnityTckHarness : ITckHarness
    {
        private readonly SampleWorldInstance _world;

        public UnityTckHarness(SampleWorldInstance world)
        {
            this._world = world ?? throw new ArgumentNullException(nameof(world));
        }

        public KernelRuntime Runtime => _world.Host.Runtime;

        public AdapterDescriptor Descriptor => SampleWorld.Descriptor;

        public Principal AgentPrincipal => SampleWorld.Agent;

        public Principal HumanPrincipal => SampleWorld.Human;

        public SecurityDomainId AgentDomain => SampleWorld.AgentDomain;

        public AuthorKey VisibleTargetKey => SampleWorld.ButtonKey;

        public CapabilityRef MutatingCapability => UiCapabilities.Invoke;

        public CapabilityRef SlowCapability => SampleWorld.SlowInvoke;

        public StateSourceKey RevisionBoundSource => SampleWorld.CounterSource;

        public RecordedPredicateRef CountAtLeastOne => SampleWorld.CountAtLeastOne;

        public RecordedPredicateRef CountAtLeastTwo => SampleWorld.CountAtLeastTwo;

        public LogicalTime LogicalNow => _world.Host.AdvanceHost.LogicalNow;

        public void SimulateManagedInput(RequestId request, ISubmissionObserver observer, bool asHuman)
        {
            _world.Ingress.SimulateManagedClick(request, observer, asHuman ? SampleWorld.Human : SampleWorld.Agent, asHuman ? Provenance.HumanDirected : Provenance.Automation);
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
                _world.Host.AdvanceHost.DriveFrame();
            }

            return frames;
        }

        public ReplayComparisonProfile RecordingProfile => SampleWorld.RecordingProfile();

        public byte[] RedactionKey => SampleWorld.RedactionKey;

        public PredicateDefinition DefinitionOf(RecordedPredicateRef predicate)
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

        public byte[] ReadArtifact(OperationId recording) => _world.Host.ArtifactStore.ReadAll(recording.Value, 8L * 1024 * 1024);

        public IReplayEnvironmentFactory ReplayEnvironments { get; } = new UnityReplayEnvironmentFactory();

        public void TearDown() => _world.Host.TearDown();
    }

    public sealed class UnityReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            return new UnityReplayEnvironment(SampleWorldInstance.Create(evidence));
        }

        private sealed class UnityReplayEnvironment : IReplayEnvironment
        {
            private readonly SampleWorldInstance _world;

            internal UnityReplayEnvironment(SampleWorldInstance world)
            {
                this._world = world;
            }

            public KernelRuntime Runtime => _world.Host.Runtime;

            public bool Advance()
            {
                _world.Host.AdvanceHost.DriveFrame();
                return _world.Host.AdvanceHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _world.Host.Runtime.Advance(new AdvanceBudget(1, long.MaxValue, _world.Host.AdvanceHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _world.Host.TearDown();
        }
    }
}
