using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Codec.CanonicalState;
using UnityKits.SignalRouter.Codec.Recording;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;
using UnityKits.SignalRouter.Recording;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    [SuppressMessage("Performance", "CA1510", Justification = "ArgumentNullException.ThrowIfNull は Unity の .NET Standard 2.1 プロファイルに存在しないため、明示的な throw を使う。")]
    public sealed class UnityAdapterHost
    {
        private static int _incarnationCounter;

        private readonly INodeSource _nodeSource;
        private readonly IIngressSource _ingress;
        private readonly UnityMonotonicClock _clock;
        private UnityAdvanceHost _pumpHost;
        private bool _started;
        private bool _tornDown;

        private UnityAdapterHost(KernelRuntime runtime, INodeSource nodeSource, IIngressSource ingress, IArtifactStore artifactStore, UnityMonotonicClock clock)
        {
            Runtime = runtime;
            this._nodeSource = nodeSource;
            this._ingress = ingress;
            ArtifactStore = artifactStore;
            this._clock = clock;
        }

        public KernelRuntime Runtime { get; }

        public IArtifactStore ArtifactStore { get; }

        public UnityAdvanceHost AdvanceHost => _pumpHost ?? throw new InvalidOperationException("The host is not started.");

        public static UnityAdapterHost Create(UnityAdapterHostOptions options, INodeSource nodeSource, IIngressSource ingress, IEvidenceCoordinator evidence = null)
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
            var kernelOptions = new KernelOptions(clock, options.RedactionKey, options.PrincipalDomains, options.RecordDomain, deterministicStateCodec: new DeterministicStateCodec());

            var store = options.ArtifactStore;
            if (evidence == null)
            {
                store = store ?? new MemoryArtifactStore();
                evidence = new DurableEvidenceCoordinator(store, new RecordingCoordinatorOptions(options.RecordingProfile, allowNonDurableStore: options.AllowNonDurableStore));
            }

            var incarnation = Interlocked.Increment(ref _incarnationCounter);
            var runtime = new KernelRuntime(new RuntimeIncarnationId(options.IncarnationPrefix + "-" + incarnation), kernelOptions, NullLogger<KernelRuntime>.Instance, evidence);

            nodeSource.Attach(runtime.Bootstrap, runtime.Registry);
            ingress.Attach(runtime.Ingress);
            return new UnityAdapterHost(runtime, nodeSource, ingress, store, clock);
        }

        public void Start(IExternalSideEffectExecutor executor)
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
            _pumpHost = new UnityAdvanceHost(_clock, executor as IUnityEffectFrameHooks);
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
