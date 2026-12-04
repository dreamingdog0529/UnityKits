using System.Text.Json;
using NUnit.Framework;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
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
                world.TearDown();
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

                Submit(world, UiCapabilities.SetValue, UiCapabilities.SetValuePayload(value), "sample-set-1");
                DriveFrames(world, 2);

                Assert.That(world.Button.Label, Is.EqualTo("hello"));
                AssertTerminalSucceeded(world, "sample-set-1");
            }
            finally
            {
                world.TearDown();
            }
        }

        [Test]
        public void ManagedClickThroughSampleIngressAppliesToTheButton()
        {
            var world = SampleWorldInstance.Create();
            try
            {
                world.Ingress.SimulateManagedClick(new OperationId("sample-click-1"), observer: null, SampleWorld.Human, Provenance.HumanDirected);
                DriveFrames(world, 2);

                Assert.That(world.Button.InvokeCount, Is.EqualTo(1));
                AssertTerminalSucceeded(world, "sample-click-1", SampleWorld.Human);
            }
            finally
            {
                world.TearDown();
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
                world.TearDown();
            }
        }

        private static void Submit(SampleWorldInstance world, CapabilityId capability, InvocationPayload payload, string operationId)
        {
            world.Kernel.Submit(new InvocationRequest(capability, TargetReference.ForKey(SampleWorld.ButtonKey), payload, new InvocationContext(SampleWorld.Agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operationId), observer: null));
        }

        private static void DriveFrames(SampleWorldInstance world, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                world.AdvanceHost.DriveFrame();
            }
        }

        private static void AssertTerminalSucceeded(SampleWorldInstance world, string operationId, Principal principal = null)
        {
            var answer = world.Kernel.GetOperation(new OperationId(operationId), principal ?? SampleWorld.Agent);
            Assert.That(answer, Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "request " + operationId + " must reach Terminal(Succeeded); observed " + answer);
        }
    }
}
