using System;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class ControlCatalogTests
    {
        private sealed class SubmissionObserver : ISubmissionObserver
        {
            internal RejectionReason? _rejected;

            public void OnAccepted(RequestId request) { }

            public void OnRejected(RequestId request, RejectionReason reason) => _rejected = reason;
        }

        private CatalogSampleWorldInstance _world;

        [SetUp]
        public void SetUp()
        {
            _world = CatalogSampleWorldInstance.Create();
        }

        [TearDown]
        public void TearDown()
        {
            _world.Host.TearDown();
        }

        [Test]
        public void RegisteringADuplicateIdThrows()
        {
            var catalog = new SampleCatalog(CatalogSampleWorldInstance.DefaultManifest);
            catalog.Register(new SampleSliderControl());
            Assert.Throws<InvalidOperationException>(() =>
                catalog.Register(new SampleSliderControl())
            );
        }

        [Test]
        public void DisposingTheRegistrationHandleUnregisters()
        {
            var catalog = new SampleCatalog(CatalogSampleWorldInstance.DefaultManifest);
            var handle = catalog.Register(new SampleSliderControl());
            Assert.AreEqual(1, catalog.Controls.Count);
            handle.Dispose();
            Assert.AreEqual(0, catalog.Controls.Count);
            handle.Dispose();
            Assert.AreEqual(0, catalog.Controls.Count);
        }

        [Test]
        public void SliderNormalizationRoundsToStepAndRejectsOutOfRange()
        {
            var spec = new SliderSpec(0, 10, 0.5);

            Assert.IsTrue(spec.TryNormalize(FieldValue.Of(3.3), out var normalized, out _));
            Assert.AreEqual(3.5, normalized.AsFloat, 1e-9);

            Assert.IsTrue(spec.TryNormalize(FieldValue.Of(9.9), out var atMax, out _));
            Assert.AreEqual(10.0, atMax.AsFloat, 1e-9);

            Assert.IsFalse(spec.TryNormalize(FieldValue.Of(10.4), out _, out var error));
            Assert.IsNotNull(error);

            Assert.IsFalse(spec.TryNormalize(FieldValue.Of("loud"), out _, out _));
        }

        [Test]
        public void InvokeThroughTheKernelAppliesAndSucceeds()
        {
            var answer = SubmitAndDrive(
                "catalog-invoke-1",
                UiCapabilities.Invoke,
                "sample-button",
                InvocationPayload.Empty,
                out _
            );
            Assert.AreEqual(InteractionOutcome.Succeeded, answer.TerminalOutcome);
            Assert.AreEqual(1, _world.ButtonState.InvokeCount);
        }

        [Test]
        public void SetValueOnTheSliderIsNormalizedBeforeItApplies()
        {
            var answer = SubmitAndDrive(
                "catalog-set-1",
                UiCapabilities.SetValue,
                "sample-slider",
                UiCapabilities.SetValuePayload(FieldValue.Of(4.2)),
                out _
            );
            Assert.AreEqual(InteractionOutcome.Succeeded, answer.TerminalOutcome);
            Assert.AreEqual(4.0, _world.Slider.Current, 1e-9);

            var descriptor = _world.Catalog.Controls[1];
            Assert.AreEqual("sample-slider", descriptor.Id);
            Assert.AreEqual(4.0, descriptor.Value.Value.AsFloat, 1e-9);
        }

        [Test]
        public void SetValueOutOfRangeFaultsAndLeavesTheControlUntouched()
        {
            var answer = SubmitAndDrive(
                "catalog-set-2",
                UiCapabilities.SetValue,
                "sample-slider",
                UiCapabilities.SetValuePayload(FieldValue.Of(99.0)),
                out _
            );
            Assert.AreEqual(InteractionOutcome.Faulted, answer.TerminalOutcome);
            Assert.AreEqual(2.5, _world.Slider.Current, 1e-9);
        }

        [Test]
        public void ClosingAControlMakesItsCapabilitiesUnavailable()
        {
            var close = SubmitAndDrive(
                "catalog-close-1",
                UiCapabilities.Close,
                "sample-button",
                InvocationPayload.Empty,
                out _
            );
            Assert.AreEqual(InteractionOutcome.Succeeded, close.TerminalOutcome);
            Assert.IsTrue(_world.ButtonState.Closed);

            var invoke = SubmitAndDrive(
                "catalog-invoke-2",
                UiCapabilities.Invoke,
                "sample-button",
                InvocationPayload.Empty,
                out var invokeObserver
            );
            Assert.AreEqual(InteractionOutcome.Rejected, invoke.TerminalOutcome);
            Assert.AreEqual(RejectionReason.CapabilityUnavailable, invoke.RejectionReason);
            Assert.IsFalse(
                invokeObserver._rejected.HasValue,
                "a dispatch rejection is not an admission answer"
            );
            Assert.AreEqual(0, _world.ButtonState.InvokeCount);
        }

        private QueryAnswer SubmitAndDrive(
            string requestId,
            CapabilityContractRef capability,
            string targetId,
            InvocationPayload payload,
            out SubmissionObserver observer
        )
        {
            observer = new SubmissionObserver();
            var id = new RequestId(requestId);
            _world.Runtime.Ingress.Submit(
                new IntentSubmission(
                    id,
                    capability,
                    TargetReference.ForKey(new AuthorKey(targetId)),
                    payload,
                    new IdentityEnvelope(
                        SampleWorld.Agent,
                        IngressPath.InProcessApi,
                        Provenance.Automation,
                        Causality.Root()
                    ),
                    observer
                )
            );

            for (var frame = 0; frame < 240; frame++)
            {
                _world.Host.PumpHost.DriveFrame();
                var answer = _world.Runtime.Queries.Query(id, SampleWorld.Agent);
                if (answer.Kind == QueryAnswerKind.Terminal)
                {
                    return answer;
                }
            }

            Assert.Fail("The request did not reach a terminal within the frame budget.");
            return default;
        }
    }
}
