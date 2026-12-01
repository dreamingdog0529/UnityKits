using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Recording;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceAdapterHost
    {
        private static int _incarnationCounter;

        private readonly ReferenceNodeSource _nodeSource;
        private bool _tornDown;

        private ReferenceAdapterHost(
            KernelRuntime runtime,
            ReferenceNodeSource nodeSource,
            ReferenceIngress ingress,
            ReferencePumpHost pumpHost,
            MemoryArtifactStore? artifactStore
        )
        {
            Runtime = runtime;
            this._nodeSource = nodeSource;
            Ingress = ingress;
            PumpHost = pumpHost;
            ArtifactStore = artifactStore;
        }

        public KernelRuntime Runtime { get; }

        public ReferenceIngress Ingress { get; }

        public ReferencePumpHost PumpHost { get; }

        public MemoryArtifactStore? ArtifactStore { get; }

        public static ReferenceAdapterHost Create(
            Func<IEffectExecutor, IEffectExecutor>? decorateExecutor = null,
            IEvidenceCoordinator? evidence = null
        )
        {
            var clock = new FrameTickClock();
            var options = new KernelOptions(
                clock,
                ReferenceWorld.RedactionKey,
                ValueArray<PrincipalDomainBinding>.From(
                    new[]
                    {
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.AgentSession,
                            ReferenceWorld.AgentDomain
                        ),
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.LocalUser,
                            ReferenceWorld.HumanDomain
                        ),
                    }
                ),
                ReferenceWorld.RecordDomain,
                canonicalStateCodec: new Codec.CanonicalState.CanonicalStateCodec()
            );
            MemoryArtifactStore? store = null;
            if (evidence == null)
            {
                store = new MemoryArtifactStore();
                evidence = new DurableEvidenceCoordinator(
                    store,
                    new RecordingCoordinatorOptions(
                        ReferenceWorld.RecordingProfile(),
                        allowNonDurableStore: true
                    )
                );
            }

            // ランタイムの incarnation には毎回ユニークな id が付きます。teardown をまたいで
            // 保持された NodeRef や permit は stale と読めるべきで、
            // 後のワールドへ解決されてしまうことがあってはいけません（guarantees.md §6.1）。
            var incarnation = System.Threading.Interlocked.Increment(ref _incarnationCounter);
            var runtime = new KernelRuntime(
                new RuntimeIncarnationId("reference-incarnation-" + incarnation),
                options,
                evidence
            );

            var nodeSource = new ReferenceNodeSource();
            nodeSource.Attach(runtime.Bootstrap, runtime.Registry);
            var ingress = new ReferenceIngress();
            ingress.Attach(runtime.Ingress);

            var referenceExecutor = new ReferenceEffectExecutor(
                runtime.Registry,
                nodeSource.TargetNode
            );
            var executor =
                decorateExecutor == null
                    ? referenceExecutor
                    : decorateExecutor(referenceExecutor)
                        ?? throw new InvalidOperationException(
                            "The executor decorator returned null."
                        );
            runtime.Start(executor);

            var pumpHost = new ReferencePumpHost(referenceExecutor, clock);
            pumpHost.Attach(runtime);
            return new ReferenceAdapterHost(runtime, nodeSource, ingress, pumpHost, store);
        }

        public void TearDown()
        {
            if (_tornDown)
            {
                return;
            }

            _tornDown = true;
            Runtime.Control.TearDownIncarnation();
            PumpHost.DriveFrames(1);
            Ingress.Detach();
            _nodeSource.Detach();
            PumpHost.Detach();
        }
    }
}
