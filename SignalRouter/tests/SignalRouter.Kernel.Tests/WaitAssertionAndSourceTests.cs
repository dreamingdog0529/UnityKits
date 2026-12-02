using System.Linq;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class WaitAssertionAndSourceTests
{
    [Test]
    public void AWaitResolvesWhenARevisionAdvanceSatisfiesIt()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture._agent, timeoutAtLogicalTime: 1000, observer);
        fixture.PumpUntilIdle();
        Assert.That(observer.Resolutions, Is.Empty, "label is still 'Save'");

        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ValueArray<NodeAttribute>.From(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.PumpUntilIdle();

        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.Satisfied));
    }

    [Test]
    public void AWaitTimesOutAgainstTheLogicalClock()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture._agent, timeoutAtLogicalTime: 150, observer);
        fixture.PumpUntilIdle();
        Assert.That(observer.Resolutions, Is.Empty);

        fixture.LogicalNow = 200;
        fixture.Pump();
        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.TimedOut));
    }

    [Test]
    public void CancellingAWaitResolvesCancelled()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        var operation = fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture._agent, timeoutAtLogicalTime: 1000, observer);
        fixture.PumpUntilIdle();

        fixture.Runtime.Control.CancelWait(operation);
        fixture.PumpUntilIdle();
        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.Cancelled));
    }

    [Test]
    public void AnUnregisteredPredicateFaultsTheWait()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(new PredicateContractRef(new PredicateContractId("nope"), new ContractVersion(1, 0)), KernelFixture._agent, timeoutAtLogicalTime: 1000, observer);
        fixture.PumpUntilIdle();
        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.Faulted));
    }

    [Test]
    public void AnAssertionBatchAnswersPerPredicateAgainstOnePinnedRead()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ValueArray<PredicateContractRef>.From(new[] { KernelFixture._labelExists, new PredicateContractRef(new PredicateContractId("nope"), new ContractVersion(1, 0)) }), KernelFixture._agent, observer));
        fixture.PumpUntilIdle();

        Assert.That(observer.Results!.Value.Count, Is.EqualTo(2));
        Assert.That(observer.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.False), "label is 'Save', the predicate expects 'Saved'");
        Assert.That(observer.Results!.Value[1].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(UnevaluableReason.UnsupportedContract)));
    }

    [Test]
    public void HiddenSourceFieldsNeverEvaluateFalseEndToEnd()
    {
        var fixture = new KernelFixture(start: false);
        var secretProbe = new PredicateContractRef(new PredicateContractId("secretProbe"), new ContractVersion(1, 0));
        fixture.Runtime.Bootstrap.RegisterPredicateContract(secretProbe, new PredicateDefinition(ValueArray<PredicateClause>.From(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/secret"), ComparisonOperator.Eq, PredicateOperand.Of("hunter2"))) })));
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();

        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ValueArray<PredicateContractRef>.From(new[] { secretProbe }), KernelFixture._agent, observer));
        fixture.PumpUntilIdle();

        Assert.That(observer.Results!.Value.Single().Outcome, Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(UnevaluableReason.Redacted)));
    }

    [Test]
    public void NoOpNeverAdvancesTheRevision()
    {
        var agentView = new ViewContractRef(new ViewContractId("agent-standard"), new ContractVersion(1, 0));
        var fixture = new KernelFixture(start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);

        SourceRevision PinRevision()
        {
            var observer = new RecordingSnapshotObserver();
            fixture.Runtime.Control.RequestSnapshot(agentView, KernelFixture._agent, "root", observer);
            fixture.PumpUntilIdle();
            return observer.Pinned.Single().Snapshot.Snapshot.Basis.Revision;
        }

        var before = PinRevision();

        var noop = new RecordingRegistrationObserver();
        fixture.Runtime.Registry.SetCapabilityAvailability(fixture.SaveNode, KernelFixture._invoke, available: true, noop);
        fixture.PumpUntilIdle();
        Assert.That(noop.Receipt!.Succeeded, Is.True, "setting availability to its current value is a successful no-op");
        Assert.That(PinRevision(), Is.EqualTo(before), "a no-op never advances the revision");

        var change = new RecordingRegistrationObserver();
        fixture.Runtime.Registry.SetCapabilityAvailability(fixture.SaveNode, KernelFixture._invoke, available: false, change);
        fixture.PumpUntilIdle();
        Assert.That(change.Receipt!.Succeeded, Is.True);
        Assert.That(PinRevision(), Is.GreaterThan(before), "a real change does advance the revision — the contrast pins the no-op case");
    }

    [Test]
    public void PublicationOverflowAnswersThePublisherExplicitly()
    {
        var fixture = new KernelFixture(perSourcePending: 1);
        fixture.PublishInventory(1);
        var second = fixture.Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ValueArray<NamedField>.From(new[] { new NamedField("count", FieldValue.Of(2L)) })), EventCausation.None));
        Assert.That(second, Is.EqualTo(PublicationAnswer.Refused));
    }

    [Test]
    public void AnExternallyCausedPublicationContaminatesTheActiveEffect()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle(); // エフェクトは引き受け済みで、完了を待っています

        fixture.PublishInventory(9, EventCausation.OfExternal("scene-loader"));
        fixture.PumpUntilIdle();

        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("ContaminationObserved"));
    }

    [Test]
    public void AnObservedExternalReportDuringTheEffectWindowContaminates()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        fixture.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("native-toggle", null, null));
        fixture.PumpUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("ContaminationObserved"));

        var idle = new KernelFixture();
        idle.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("native-toggle", null, null));
        idle.PumpUntilIdle();
        Assert.That(idle.TraceKinds(), Has.None.StartsWith("ContaminationObserved"));
        Assert.That(idle.TraceKinds(), Has.Some.StartsWith("ObservedExternal"));
    }
}
