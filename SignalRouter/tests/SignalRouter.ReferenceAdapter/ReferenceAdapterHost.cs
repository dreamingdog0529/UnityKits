using System;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceAdapterHost
    {
        private static int _incarnationCounter;

        private readonly ReferenceNodeSource _nodeSource;
        private bool _tornDown;

        private ReferenceAdapterHost(KernelRuntime runtime, ReferenceNodeSource nodeSource, ReferenceIngress ingress, ReferenceAdvanceHost pumpHost, MemoryArtifactStore? artifactStore)
        {
            Runtime = runtime;
            this._nodeSource = nodeSource;
            Ingress = ingress;
            AdvanceHost = pumpHost;
            ArtifactStore = artifactStore;
        }

        public KernelRuntime Runtime { get; }

        public ReferenceIngress Ingress { get; }

        public ReferenceAdvanceHost AdvanceHost { get; }

        public MemoryArtifactStore? ArtifactStore { get; }

        public static ReferenceAdapterHost Create(Func<IExternalSideEffectExecutor, IExternalSideEffectExecutor>? decorateExecutor = null, IEvidenceCoordinator? evidence = null)
        {
            var clock = new FrameTickClock();
            var options = new KernelOptions(clock, ReferenceWorld.RedactionKey, ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, ReferenceWorld.AgentDomain), new PrincipalDomainBinding(Principal.WellKnownKinds.LocalUser, ReferenceWorld.HumanDomain) }), ReferenceWorld.RecordDomain, deterministicStateCodec: new DeterministicStateCodec());
            MemoryArtifactStore? store = null;
            if (evidence == null)
            {
                store = new MemoryArtifactStore();
                evidence = new DurableEvidenceCoordinator(store, new RecordingCoordinatorOptions(ReferenceWorld.RecordingProfile(), allowNonDurableStore: true));
            }

            var incarnation = System.Threading.Interlocked.Increment(ref _incarnationCounter);
            var runtime = new KernelRuntime(new RuntimeIncarnationId("reference-incarnation-" + incarnation), options, NullLogger<KernelRuntime>.Instance, evidence);

            var nodeSource = new ReferenceNodeSource();
            nodeSource.Attach(runtime.Bootstrap, runtime.Registry);
            var ingress = new ReferenceIngress();
            ingress.Attach(runtime.Ingress);

            var referenceExecutor = new ReferenceExternalSideEffectExecutor(runtime.Registry, nodeSource.TargetNode);
            var executor = decorateExecutor == null ? referenceExecutor : decorateExecutor(referenceExecutor) ?? throw new InvalidOperationException("The executor decorator returned null.");
            runtime.Start(executor);

            var pumpHost = new ReferenceAdvanceHost(referenceExecutor, clock);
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
            AdvanceHost.DriveFrames(1);
            Ingress.Detach();
            _nodeSource.Detach();
            AdvanceHost.Detach();
        }
    }
}
