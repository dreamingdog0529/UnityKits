using System.Linq;
using System.Text;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Tck;

namespace SignalRouter.ReferenceAdapter.Tests;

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
        Assert.That(
            report.Aggregate,
            Is.EqualTo(TckAggregate.Passed),
            "with the staged obligations live, a conformant adapter reaches Passed"
        );
    }

    private static CollectingObserver Submit(
        ReferenceAdapterHost host,
        CapabilityContractRef capability,
        string request
    )
    {
        var observer = new CollectingObserver();
        host.Runtime.Ingress.Submit(
            new IntentSubmission(
                new RequestId(request),
                capability,
                TargetReference.ForKey(ReferenceWorld.TargetKey),
                InvocationPayload.Empty,
                new IdentityEnvelope(
                    ReferenceWorld.Agent,
                    IngressPath.InProcessApi,
                    Provenance.Automation,
                    Causality.Root()
                ),
                observer
            )
        );
        return observer;
    }

    private sealed class CollectingObserver : ISubmissionObserver
    {
        internal int AcceptedCount { get; private set; }

        internal RejectionReason? LastRejection { get; private set; }

        public void OnAccepted(RequestId request) => AcceptedCount++;

        public void OnRejected(RequestId request, RejectionReason reason) => LastRejection = reason;
    }

    [Test]
    public void TheFastEffectCompletesWithinItsSingleDeclaredFrame()
    {
        var host = ReferenceAdapterHost.Create();
        try
        {
            var observer = Submit(host, ReferenceWorld.SetLabel, "fast-1");
            host.PumpHost.DriveFrames(1);
            Assert.That(observer.AcceptedCount, Is.EqualTo(1));
            Assert.That(
                host.Runtime.Queries.Query(new RequestId("fast-1"), ReferenceWorld.Agent),
                Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded))
            );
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
            host.PumpHost.DriveFrames(1);
            Assert.That(
                host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent),
                Is.EqualTo(QueryAnswer.Pending),
                "the slow effect spans frames — no terminal after the adopting frame"
            );

            host.PumpHost.DriveFrames(ReferenceEffectExecutor.SlowEffectFrames);
            Assert.That(
                host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent),
                Is.EqualTo(QueryAnswer.Pending),
                "FrameCommitted evidence is reported only after the fence phase, so the "
                    + "terminal cannot commit in the maturing frame itself"
            );

            host.PumpHost.DriveFrames(1);
            Assert.That(
                host.Runtime.Queries.Query(new RequestId("slow-1"), ReferenceWorld.Agent),
                Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded))
            );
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
            host.PumpHost.DriveFrames(1);
            host.Runtime.Control.RequestCancel(new RequestId("slow-cancel"));
            host.PumpHost.DriveFrames(ReferenceEffectExecutor.SlowEffectFrames + 1);

            Assert.That(
                host.Runtime.Queries.Query(new RequestId("slow-cancel"), ReferenceWorld.Agent),
                Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled))
            );
            var protocolRejections = host
                .Runtime.Trace.Snapshot()
                .Count(semanticEvent => semanticEvent.DetailCode == "CompletionRejected");
            Assert.That(
                protocolRejections,
                Is.Zero,
                "the matured slow path must not race a second completion after the cancel"
            );
        }
        finally
        {
            host.TearDown();
        }
    }

    [Test]
    public void AnUnsupportedCapabilityContractIsRefusedAtAdoption()
    {
        // 起動の時点で知っている能力は宣言された2つだけなので、宣言されていないものは
        // 受け付けで拒否されます。観測の上では、能力がないのと同じです
        // （guarantees.md §3.5）。
        var host = ReferenceAdapterHost.Create();
        try
        {
            var observer = Submit(
                host,
                new CapabilityContractRef(
                    new CapabilityContractId("Undeclared"),
                    new ContractVersion(1, 0)
                ),
                "undeclared-1"
            );
            host.PumpHost.DriveFrames(1);
            Assert.That(observer.LastRejection, Is.EqualTo(RejectionReason.CapabilityUnavailable));
        }
        finally
        {
            host.TearDown();
        }
    }

    [Test]
    public void TearDownIsIdempotent()
    {
        var host = ReferenceAdapterHost.Create();
        host.TearDown();
        Assert.DoesNotThrow((System.Action)host.TearDown);
    }
}
