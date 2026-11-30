using System;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleWorldInstance
    {
        private SampleWorldInstance(
            UnityAdapterHost host,
            SampleButtonState button,
            SampleIngress ingress,
            SampleNodeSource nodes
        )
        {
            Host = host;
            Button = button;
            Ingress = ingress;
            Nodes = nodes;
        }

        public UnityAdapterHost Host { get; }

        public SampleButtonState Button { get; }

        public SampleIngress Ingress { get; }

        public SampleNodeSource Nodes { get; }

        public static SampleWorldInstance Create(
            IEvidenceCoordinator evidence = null,
            IArtifactStore store = null
        )
        {
            var button = new SampleButtonState();
            var nodes = new SampleNodeSource(button);
            var ingress = new SampleIngress();
            var options = new UnityAdapterHostOptions(
                "unity-sample",
                SampleWorld.RedactionKey,
                ValueArray<PrincipalDomainBinding>.From(
                    new[]
                    {
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.AgentSession,
                            SampleWorld.AgentDomain
                        ),
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.LocalUser,
                            SampleWorld.HumanDomain
                        ),
                    }
                ),
                SampleWorld.RecordDomain,
                SampleWorld.RecordingProfile()
            )
            {
                ArtifactStore = store,
                AllowNonDurableStore = store == null,
            };

            var host = UnityAdapterHost.Create(options, nodes, ingress, evidence);
            var executor = new SampleEffectExecutor(
                host.Runtime.Registry,
                nodes.ButtonNode,
                button
            );
            host.Start(executor);
            return new SampleWorldInstance(host, button, ingress, nodes);
        }
    }
}
