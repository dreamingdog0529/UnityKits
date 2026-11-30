using System;
using System.Threading;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.CanonicalState;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Recording;

namespace SignalRouter.Adapter.Unity
{
    public sealed class UnityAdapterHost
    {
        private static int incarnationCounter;

        private readonly INodeSource nodeSource;
        private readonly IIngressSource ingress;
        private readonly UnityMonotonicClock clock;
        private UnityPumpHost pumpHost;
        private bool started;
        private bool tornDown;

        private UnityAdapterHost(
            KernelRuntime runtime,
            INodeSource nodeSource,
            IIngressSource ingress,
            IArtifactStore artifactStore,
            UnityMonotonicClock clock
        )
        {
            Runtime = runtime;
            this.nodeSource = nodeSource;
            this.ingress = ingress;
            ArtifactStore = artifactStore;
            this.clock = clock;
        }

        public KernelRuntime Runtime { get; }

        public IArtifactStore ArtifactStore { get; }

        public UnityPumpHost PumpHost =>
            pumpHost ?? throw new InvalidOperationException("The host is not started.");

        public static UnityAdapterHost Create(
            UnityAdapterHostOptions options,
            INodeSource nodeSource,
            IIngressSource ingress,
            IEvidenceCoordinator evidence = null
        )
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (nodeSource == null)
            {
                throw new ArgumentNullException(nameof(nodeSource));
            }

            if (ingress == null)
            {
                throw new ArgumentNullException(nameof(ingress));
            }

            var clock = new UnityMonotonicClock();
            var kernelOptions = new KernelOptions(
                clock,
                options.RedactionKey,
                options.PrincipalDomains,
                options.RecordDomain,
                canonicalStateCodec: new CanonicalStateCodec()
            );

            var store = options.ArtifactStore;
            if (evidence == null)
            {
                store = store ?? new MemoryArtifactStore();
                evidence = new DurableEvidenceCoordinator(
                    store,
                    new RecordingCoordinatorOptions(
                        options.RecordingProfile,
                        allowNonDurableStore: options.AllowNonDurableStore
                    )
                );
            }

            var incarnation = Interlocked.Increment(ref incarnationCounter);
            var runtime = new KernelRuntime(
                new RuntimeIncarnationId(options.IncarnationPrefix + "-" + incarnation),
                kernelOptions,
                evidence
            );

            nodeSource.Attach(runtime.Bootstrap, runtime.Registry);
            ingress.Attach(runtime.Ingress);
            return new UnityAdapterHost(runtime, nodeSource, ingress, store, clock);
        }

        public void Start(IEffectExecutor executor)
        {
            if (started)
            {
                throw new InvalidOperationException("The host is already started.");
            }

            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            started = true;
            Runtime.Start(executor);
            pumpHost = new UnityPumpHost(clock, executor as IUnityEffectFrameHooks);
            pumpHost.Attach(Runtime);
        }

        public void TearDown()
        {
            if (tornDown)
            {
                return;
            }

            tornDown = true;
            Runtime.Control.TearDownIncarnation();
            if (started)
            {
                if (pumpHost.FrameOpen)
                {
                    pumpHost.DriveLateUpdatePhase();
                }
                else
                {
                    pumpHost.DriveFrame();
                }
            }

            ingress.Detach();
            nodeSource.Detach();
            if (started)
            {
                pumpHost.Detach();
            }
        }
    }
}
