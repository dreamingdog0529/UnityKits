using System;
using System.IO;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Replay;
using SignalRouter.Tck;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class UnityTckHarnessFactory : ITckHarnessFactory
    {
        public ITckHarness Create()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "signalrouter-adapter-unity",
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            return new UnityTckHarness(
                SampleWorldInstance.Create(store: new FileArtifactStore(root))
            );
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

        public CapabilityContractRef MutatingCapability => UiCapabilities.Invoke;

        public CapabilityContractRef SlowCapability => SampleWorld.SlowInvoke;

        public StateSourceKey RevisionBoundSource => SampleWorld.CounterSource;

        public PredicateContractRef CountAtLeastOne => SampleWorld.CountAtLeastOne;

        public PredicateContractRef CountAtLeastTwo => SampleWorld.CountAtLeastTwo;

        public LogicalTime LogicalNow => _world.Host.PumpHost.LogicalNow;

        public void SimulateManagedInput(
            RequestId request,
            ISubmissionObserver observer,
            bool asHuman
        )
        {
            _world.Ingress.SimulateManagedClick(
                request,
                observer,
                asHuman ? SampleWorld.Human : SampleWorld.Agent,
                asHuman ? Provenance.HumanDirected : Provenance.Automation
            );
        }

        public void SimulateExternalMutation() => _world.Ingress.SimulateExternalMutation();

        public PublicationAnswer PublishCount(long count)
        {
            return _world.Ingress.Publish(
                new SourceDocument(
                    ValueArray<NamedField>.From(
                        new[] { new NamedField("count", FieldValue.Of(count)) }
                    )
                )
            );
        }

        public PublicationAnswer PublishUndeclaredField()
        {
            return _world.Ingress.Publish(
                new SourceDocument(
                    ValueArray<NamedField>.From(
                        new[] { new NamedField("undeclared", FieldValue.Of(1L)) }
                    )
                )
            );
        }

        public int DriveFrames(int frames)
        {
            if (frames < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(frames),
                    "Frames must not be negative."
                );
            }

            for (var i = 0; i < frames; i++)
            {
                _world.Host.PumpHost.DriveFrame();
            }

            return frames;
        }

        public ReplayComparisonProfile RecordingProfile => SampleWorld.RecordingProfile();

        public byte[] RedactionKey => SampleWorld.RedactionKey;

        public PredicateDefinition DefinitionOf(PredicateContractRef predicate)
        {
            if (predicate.Equals(SampleWorld.CountAtLeastOne))
            {
                return SampleWorld.CountPredicate(1);
            }

            if (predicate.Equals(SampleWorld.CountAtLeastTwo))
            {
                return SampleWorld.CountPredicate(2);
            }

            throw new ArgumentException(
                "Not a registered sample predicate: " + predicate,
                nameof(predicate)
            );
        }

        public byte[] ReadArtifact(OperationId recording) =>
            _world.Host.ArtifactStore.ReadAll(recording.Value, 8L * 1024 * 1024);

        public IReplayEnvironmentFactory ReplayEnvironments { get; } =
            new UnityReplayEnvironmentFactory();

        public void TearDown() => _world.Host.TearDown();
    }

    public sealed class UnityReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(RecordingOpened opened, IEvidenceCoordinator evidence)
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
                // フレームフェーズ制のワールドが正直に支えられる一番細かい粒度は、フレーム
                // まるごと1つです。効果が適用されるのはフレームのフックのところだけで、
                // pump のターンの間で起きることはありません。アイドルの契約も守られます。残りの仕事を
                // 見なかったフレームは false を返すので、ドライバーの猶予ウィンドウがカウントダウンを
                // 数えられるようになります。ステップ上限まで空回りすることはありません。
                _world.Host.PumpHost.DriveFrame();
                return _world.Host.PumpHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                // 素の1ターンだけの pump です。admission はカーネルの仕事なので、フレームの
                // フックは走らず、効果が始まることもありません。単調時計は動きません
                // （カーネルの要件は非減少であることだけです）。論理時計はホストの今の
                // 読み取り値をそのまま出し直します。
                _world.Host.Runtime.Pump(
                    new PumpBudget(
                        1,
                        long.MaxValue,
                        _world.Host.PumpHost.LogicalNow,
                        FramePhase.Update
                    )
                );
            }

            public void Dispose() => _world.Host.TearDown();
        }
    }
}
