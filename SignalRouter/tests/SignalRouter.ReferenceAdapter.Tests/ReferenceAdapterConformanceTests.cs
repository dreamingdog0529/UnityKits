using System.Collections.Immutable;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.ReferenceAdapter.Tests;

public sealed class ReferenceAdapterConformanceTests
{
    [Test]
    public void TheReferenceAdapterPassesEveryCheck()
    {
        var report = TckSuite.Run(new ReferenceTckHarnessFactory());

        var failures = new StringBuilder();
        foreach (var check in report.Checks)
        {
            if (check.Status != TckCheckStatus.Passed)
            {
                failures.AppendLine(check.ToString());
            }
        }

        Assert.That(failures.Length, Is.Zero, "non-passing checks:\n" + failures);
        Assert.That(report.Aggregate, Is.EqualTo(TckAggregate.Passed), "with the staged obligations live, a conformant adapter reaches Passed");
    }

    private static CollectingObserver Submit(ReferenceAdapterHost host, CapabilityRef capability, string request)
    {
        var observer = new CollectingObserver();
        host.Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), capability, TargetReference.ForKey(ReferenceWorld.TargetKey), InvocationPayload.Empty, new IdentityEnvelope(ReferenceWorld.Agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer));
        return observer;
    }

    private sealed class CollectingObserver : ISubmissionObserver
    {
        internal int AcceptedCount { get; private set; }

        internal OutcomeReason? LastRejection { get; private set; }

        public void OnAccepted(RequestId request) => AcceptedCount++;

        public void OnRejected(RequestId request, OutcomeReason reason) => LastRejection = reason;
    }

    [Test]
    public void TheFastEffectCompletesWithinItsSingleDeclaredFrame()
    {
        var host = ReferenceAdapterHost.Create();
        try
        {
            var observer = Submit(host, ReferenceWorld.SetLabel, "fast-1");
            host.AdvanceHost.DriveFrames(1);
            Assert.That(observer.AcceptedCount, Is.EqualTo(1));
            Assert.That(host.Runtime.Queries.Query(new RequestId("fast-1"), ReferenceWorld.Agent), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
        }
        finally
        {
            host.TearDown();
        }
    }

    [Test]
    public void TheSlowEffectStaysInFlightAcrossFramesAndThenCommits()
    {
        var host = ReferenceAdapterHost.Create();
        try
        {
            Submit(host, ReferenceWorld.SlowSetLabel, "slow-1");
            host.AdvanceHost.DriveFrames(1);
            Assert.That(host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent), Is.EqualTo(QueryAnswer.Pending), "the slow effect spans frames — no terminal after the adopting frame");

            host.AdvanceHost.DriveFrames(ReferenceExternalSideEffectExecutor.SlowEffectFrames);
            Assert.That(host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent), Is.EqualTo(QueryAnswer.Pending), "FrameCommitted evidence is reported only after the fence phase, so the " + "terminal cannot commit in the maturing frame itself");

            host.AdvanceHost.DriveFrames(1);
            Assert.That(host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
        }
        finally
        {
            host.TearDown();
        }
    }

    [Test]
    public void CancellingTheSlowEffectInFlightResolvesCancelledExactlyOnce()
    {
        var host = ReferenceAdapterHost.Create();
        try
        {
            Submit(host, ReferenceWorld.SlowSetLabel, "slow-cancel");
            host.AdvanceHost.DriveFrames(1);
            host.Runtime.Control.RequestCancel(new RequestId("slow-cancel"));
            host.AdvanceHost.DriveFrames(ReferenceExternalSideEffectExecutor.SlowEffectFrames + 1);

            Assert.That(host.Runtime.Queries.Query(new RequestId("slow-cancel"), ReferenceWorld.Agent), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled)));
            var protocolRejections = host.Runtime.Trace.Snapshot().Count(semanticEvent => semanticEvent.DetailCode == "CompletionRejected");
            Assert.That(protocolRejections, Is.Zero, "the matured slow path must not race a second completion after the cancel");
        }
        finally
        {
            host.TearDown();
        }
    }

    [Test]
    public void AnUnsupportedCapabilityContractIsRefusedAtAdoption()
    {
        var host = ReferenceAdapterHost.Create();
        try
        {
            var observer = Submit(host, new CapabilityRef(new CapabilityId("Undeclared"), new ContractVersion(1, 0)), "undeclared-1");
            host.AdvanceHost.DriveFrames(1);
            Assert.That(observer.LastRejection, Is.EqualTo(OutcomeReason.CapabilityUnavailable));
        }
        finally
        {
            host.TearDown();
        }
    }

    private sealed class RegistrationObserver : IRegistrationObserver
    {
        internal RegistrationReceipt? Receipt { get; private set; }

        public void OnCompleted(RegistrationReceipt receipt) => Receipt = receipt;
    }

    [Test]
    public void RetainedHandlesReadStaleAfterTeardownAndNeverResolveIntoALaterWorld()
    {
        var first = ReferenceAdapterHost.Create();
        var register = new RegistrationObserver();
        var visible = new ExposurePolicy(ImmutableArray.CreateRange(new[] { ReferenceWorld.AgentDomain, ReferenceWorld.HumanDomain }));
        first.Runtime.Registry.Register(new NodeRegistration(new AuthorKey("retained"), NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, visible), register);
        first.AdvanceHost.DriveFrames(1);
        Assert.That(register.Receipt!.Succeeded, Is.True);
        var retained = register.Receipt.Node!.Value;
        first.TearDown();

        var second = ReferenceAdapterHost.Create();
        try
        {
            Assert.That(second.Runtime.Incarnation, Is.Not.EqualTo(retained.Incarnation), "each runtime incarnation gets a unique id");

            var update = new RegistrationObserver();
            second.Runtime.Registry.UpdateAttributes(retained, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Hijacked"), Sensitivity.Standard) }), update);
            second.AdvanceHost.DriveFrames(1);
            Assert.That(update.Receipt!.Succeeded, Is.False, "a NodeRef retained across teardown reads as stale in the later world — it never resolves into it");

            var unregister = new RegistrationObserver();
            second.Runtime.Registry.Unregister(retained, unregister);
            second.AdvanceHost.DriveFrames(1);
            Assert.That(unregister.Receipt!.Succeeded, Is.False);
        }
        finally
        {
            second.TearDown();
        }
    }

    [Test]
    public void FixtureReproducesTheRecordedBaseExactlyOnEveryCreation()
    {
        var report = TckSuite.Run(new ReferenceTckHarnessFactory());

        var check = report.Checks.Single(c => c.CheckId == "fixture-reset-contract");
        Assert.That(check.Status, Is.EqualTo(TckCheckStatus.Passed), "the fixture contract must reproduce the recorded E1 base on every creation — the first twin is dirtied before disposal, so a factory returning the live world without reset would fail the second creation");
    }

    [Test]
    public void TearDownIsIdempotent()
    {
        var host = ReferenceAdapterHost.Create();
        host.TearDown();
        Assert.DoesNotThrow((System.Action)host.TearDown);
    }
}
