using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleWorldInstance
    {
        private static int _instanceCounter;

        private bool _tornDown;

        private SampleWorldInstance(SignalRouterKernel kernel, UnityAdvanceHost advanceHost, SampleButtonState button, SampleInvocationSource ingress, SampleNodeSource nodes, ISessionStore sessionStore)
        {
            Kernel = kernel;
            AdvanceHost = advanceHost;
            Button = button;
            Ingress = ingress;
            Nodes = nodes;
            SessionStore = sessionStore;
        }

        public SignalRouterKernel Kernel { get; }

        public UnityAdvanceHost AdvanceHost { get; }

        public SampleButtonState Button { get; }

        public SampleInvocationSource Ingress { get; }

        public SampleNodeSource Nodes { get; }

        public ISessionStore SessionStore { get; }

        public static SampleWorldInstance Create(ISessionRecorder recorder = null, ISessionStore store = null)
        {
            var clock = new UnityMonotonicClock();
            if (recorder == null)
            {
                store ??= new InMemorySessionStore();
                recorder = new DurableSessionRecorder(store, new RecordingOptions(SampleWorld.RecordingProfile(), allowNonDurableStore: true));
            }

            var instance = Interlocked.Increment(ref _instanceCounter);
            var options = new SignalRouterOptions
            {
                Clock = clock,
                InstanceId = "unity-sample-" + instance,
                StateCodec = DeterministicStateCodec.Default,
                Recorder = recorder,
                Security = new SecurityOptions(defaultRecordDomain: SampleWorld.RecordDomain, principalDomains: new Dictionary<string, string>(StringComparer.Ordinal) { [Principal.WellKnownKinds.AgentSession] = SampleWorld.AgentDomain, [Principal.WellKnownKinds.LocalUser] = SampleWorld.HumanDomain }, defaultPrincipalDomain: SampleWorld.AgentDomain),
                Redaction = new RedactionOptions(SampleWorld.RedactionKey, SampleWorld.RedactionPolicy),
                Logger = NullLogger<SignalRouterKernel>.Instance,
            };

            var kernel = new SignalRouterKernel(options);
            var button = new SampleButtonState();
            var nodes = new SampleNodeSource(button);
            nodes.Attach(kernel.Registry);
            var ingress = new SampleInvocationSource();
            ingress.Attach(kernel);
            var executor = new SampleEffectExecutor(kernel.Registry, nodes.ButtonNode, button);
            kernel.Start(executor);
            var advanceHost = new UnityAdvanceHost(clock, executor);
            advanceHost.Attach(kernel);
            return new SampleWorldInstance(kernel, advanceHost, button, ingress, nodes, store);
        }

        public void TearDown()
        {
            if (_tornDown)
            {
                return;
            }

            _tornDown = true;
            Kernel.TearDown();
            AdvanceHost.DriveFrame();
            Ingress.Detach();
            Nodes.Detach();
            AdvanceHost.Detach();
            Kernel.Dispose();
        }
    }
}
