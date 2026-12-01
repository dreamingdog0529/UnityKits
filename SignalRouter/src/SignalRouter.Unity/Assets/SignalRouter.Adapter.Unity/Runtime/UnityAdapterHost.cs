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
        private static int _incarnationCounter;

        private readonly INodeSource _nodeSource;
        private readonly IIngressSource _ingress;
        private readonly UnityMonotonicClock _clock;
        private UnityPumpHost _pumpHost;
        private bool _started;
        private bool _tornDown;

        private UnityAdapterHost(
            KernelRuntime runtime,
            INodeSource nodeSource,
            IIngressSource ingress,
            IArtifactStore artifactStore,
            UnityMonotonicClock clock
        )
        {
            Runtime = runtime;
            this._nodeSource = nodeSource;
            this._ingress = ingress;
            ArtifactStore = artifactStore;
            this._clock = clock;
        }

        public KernelRuntime Runtime { get; }

        public IArtifactStore ArtifactStore { get; }

        public UnityPumpHost PumpHost =>
            _pumpHost ?? throw new InvalidOperationException("The host is not started.");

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

            var incarnation = Interlocked.Increment(ref _incarnationCounter);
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
            if (_started)
            {
                throw new InvalidOperationException("The host is already started.");
            }

            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            _started = true;
            Runtime.Start(executor);
            _pumpHost = new UnityPumpHost(_clock, executor as IUnityEffectFrameHooks);
            _pumpHost.Attach(Runtime);
        }

        public void TearDown()
        {
            if (_tornDown)
            {
                return;
            }

            _tornDown = true;
            Runtime.Control.TearDownIncarnation();
            if (_started)
            {
                if (_pumpHost.FrameOpen)
                {
                    _pumpHost.DriveLateUpdatePhase();
                }
                else
                {
                    _pumpHost.DriveFrame();
                }
            }

            _ingress.Detach();
            _nodeSource.Detach();
            if (_started)
            {
                _pumpHost.Detach();
            }
        }
    }
}
