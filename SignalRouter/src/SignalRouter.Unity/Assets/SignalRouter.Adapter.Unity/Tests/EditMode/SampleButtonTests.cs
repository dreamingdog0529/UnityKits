using System.Text.Json;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleButtonTests
    {
        [Test]
        public void InvokeThroughIngressAppliesToTheButton()
        {
            var world = SampleWorldInstance.Create();
            try
            {
                Submit(world, UiCapabilities.Invoke, InvocationPayload.Empty, "sample-invoke-1");
                DriveFrames(world, 2);

                Assert.That(world.Button.InvokeCount, Is.EqualTo(1));
                Assert.That(world.Button.Label, Is.EqualTo("invoked-1"));
                AssertTerminalSucceeded(world, "sample-invoke-1");
            }
            finally
            {
                world.Host.TearDown();
            }
        }

        [Test]
        public void SetValueThroughIngressAppliesTheJsonValue()
        {
            var world = SampleWorldInstance.Create();
            try
            {
                FieldValue value;
                using (var document = JsonDocument.Parse("{\"value\":\"hello\"}"))
                {
                    value = FieldValueJson.FromJson(document.RootElement.GetProperty("value"));
                }

                Submit(
                    world,
                    UiCapabilities.SetValue,
                    UiCapabilities.SetValuePayload(value),
                    "sample-set-1"
                );
                DriveFrames(world, 2);

                Assert.That(world.Button.Label, Is.EqualTo("hello"));
                AssertTerminalSucceeded(world, "sample-set-1");
            }
            finally
            {
                world.Host.TearDown();
            }
        }

        [Test]
        public void ManagedClickThroughSampleIngressAppliesToTheButton()
        {
            var world = SampleWorldInstance.Create();
            try
            {
                world.Ingress.SimulateManagedClick(
                    new RequestId("sample-click-1"),
                    observer: null,
                    SampleWorld.Human,
                    Provenance.HumanDirected
                );
                DriveFrames(world, 2);

                Assert.That(world.Button.InvokeCount, Is.EqualTo(1));
                // クエリは principal に紐づいています。人間のリクエストが見えるのは
                // 人間の principal に対してで、エージェントに対してではありません。
                AssertTerminalSucceeded(world, "sample-click-1", SampleWorld.Human);
            }
            finally
            {
                world.Host.TearDown();
            }
        }

        [Test]
        public void CloseThroughIngressClosesTheButton()
        {
            var world = SampleWorldInstance.Create();
            try
            {
                Submit(world, UiCapabilities.Close, InvocationPayload.Empty, "sample-close-1");
                DriveFrames(world, 2);

                Assert.That(world.Button.Closed, Is.True);
                AssertTerminalSucceeded(world, "sample-close-1");
            }
            finally
            {
                world.Host.TearDown();
            }
        }

        private static void Submit(
            SampleWorldInstance world,
            CapabilityContractRef capability,
            InvocationPayload payload,
            string requestId
        )
        {
            world.Host.Runtime.Ingress.Submit(
                new IntentSubmission(
                    new RequestId(requestId),
                    capability,
                    TargetReference.ForKey(SampleWorld.ButtonKey),
                    payload,
                    new IdentityEnvelope(
                        SampleWorld.Agent,
                        IngressPath.InProcessApi,
                        Provenance.Automation,
                        Causality.Root()
                    ),
                    observer: null
                )
            );
        }

        private static void DriveFrames(SampleWorldInstance world, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                world.Host.PumpHost.DriveFrame();
            }
        }

        private static void AssertTerminalSucceeded(
            SampleWorldInstance world,
            string requestId,
            Principal observer = null
        )
        {
            var answer = world.Host.Runtime.Queries.Query(
                new RequestId(requestId),
                observer ?? SampleWorld.Agent
            );
            Assert.That(
                answer,
                Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)),
                "request " + requestId + " must reach Terminal(Succeeded); observed " + answer
            );
        }
    }
}
