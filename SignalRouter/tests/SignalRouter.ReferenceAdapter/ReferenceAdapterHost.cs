using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceAdapterHost
    {
        private static int _instanceCounter;

        private readonly ReferenceNodeSource _nodeSource;
        private bool _tornDown;

        private ReferenceAdapterHost(SignalRouterKernel kernel, ReferenceNodeSource nodeSource, ReferenceInvocationSource invocationSource, ReferenceAdvanceHost pumpHost, InMemorySessionStore? sessionStore)
        {
            Kernel = kernel;
            _nodeSource = nodeSource;
            InvocationSource = invocationSource;
            AdvanceHost = pumpHost;
            SessionStore = sessionStore;
        }

        public SignalRouterKernel Kernel { get; }

        public ReferenceInvocationSource InvocationSource { get; }

        public ReferenceAdvanceHost AdvanceHost { get; }

        public InMemorySessionStore? SessionStore { get; }

        public static ReferenceAdapterHost Create(Func<ISideEffectExecutor, ISideEffectExecutor>? decorateExecutor = null, ISessionRecorder? recorder = null)
        {
            var clock = new FrameTickClock();
            InMemorySessionStore? store = null;
            if (recorder == null)
            {
                store = new InMemorySessionStore();
                recorder = new DurableSessionRecorder(store, new RecordingOptions(ReferenceWorld.RecordingProfile(), allowNonDurableStore: true));
            }

            var instance = Interlocked.Increment(ref _instanceCounter);
            var options = new SignalRouterOptions
            {
                Clock = clock,
                InstanceId = "reference-instance-" + instance,
                StateCodec = new DeterministicStateCodec(),
                Recorder = recorder,
                Security = new SecurityOptions(
                    defaultRecordDomain: ReferenceWorld.RecordDomain,
                    principalDomains: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [Principal.WellKnownKinds.AgentSession] = ReferenceWorld.AgentDomain,
                        [Principal.WellKnownKinds.LocalUser] = ReferenceWorld.HumanDomain,
                    },
                    defaultPrincipalDomain: ReferenceWorld.AgentDomain),
                Redaction = new RedactionOptions(ReferenceWorld.RedactionKey, ReferenceWorld.RedactionPolicy),
                Logger = NullLogger<SignalRouterKernel>.Instance,
            };

            var kernel = new SignalRouterKernel(options);

            var nodeSource = new ReferenceNodeSource();
            nodeSource.Attach(kernel.Registry);
            var invocationSource = new ReferenceInvocationSource();
            invocationSource.Attach(kernel);

            var referenceExecutor = new ReferenceExternalSideEffectExecutor(kernel.Registry, nodeSource.TargetNode);
            var executor = decorateExecutor == null ? referenceExecutor : decorateExecutor(referenceExecutor) ?? throw new InvalidOperationException("The executor decorator returned null.");
            kernel.Start(executor);

            var pumpHost = new ReferenceAdvanceHost(referenceExecutor, clock);
            pumpHost.Attach(kernel);
            return new ReferenceAdapterHost(kernel, nodeSource, invocationSource, pumpHost, store);
        }

        public void TearDown()
        {
            if (_tornDown)
            {
                return;
            }

            _tornDown = true;
            Kernel.TearDown();
            AdvanceHost.DriveFrames(1);
            InvocationSource.Detach();
            _nodeSource.Detach();
            AdvanceHost.Detach();
        }
    }
}
