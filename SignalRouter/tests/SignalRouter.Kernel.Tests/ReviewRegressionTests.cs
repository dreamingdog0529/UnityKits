using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class ReviewRegressionTests
{
    private static readonly CompletionProfileRef _acknowledged = new(new CompletionProfileId("AdapterAcknowledged"), new ContractVersion(1, 0));

    private static CompletionEvidence Ack() => new(_acknowledged, CompletionEvidenceKind.AdapterAcknowledged, default);

    private static CompletionEvidence Applied() => new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void AnAcknowledgedCompletionNeverImpliesTheFence()
    {
        var fixture = new KernelFixture(invokeProfile: _acknowledged);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Ack()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending), "no fence, no observation, no terminal");

        fixture.Executor.FenceLast();
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void PendingTerminalEvidenceIsRetriedAndGatesContinuations()
    {
        var coordinator = new ScriptedCoordinator { TerminalAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()), ImmutableArray.CreateRange(new[] { new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) }));
        var report = fixture.Advance();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the true terminal is committed and queryable while the recording lags");
        Assert.That(fixture.Query("continuation-1-0").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown), "the child is not admitted before the parent's evidence is durable");
        Assert.That(report.WorkRemaining, Is.True);

        coordinator.TerminalAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("continuation-1-0").Kind, Is.EqualTo(QueryAnswerKind.Pending));
        Assert.That(coordinator.Terminals.Single().Continuations.Length, Is.EqualTo(1));
    }

    [Test]
    public void TheCoordinatorReceivesFullAdmissionMaterial()
    {
        var coordinator = new ScriptedCoordinator();
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        var evidence = coordinator.Admissions.Single();
        Assert.That(evidence.Request, Is.EqualTo(new RequestId("r1")));
        Assert.That(evidence.Order, Is.EqualTo(new LogicalOrder(1)));
        Assert.That(evidence.ResolvedTarget.AuthorKey, Is.EqualTo(new AuthorKey("save")));
        Assert.That(evidence.Envelope.Principal, Is.EqualTo(KernelFixture._agent));
    }

    [Test]
    public void ACompletionWithMismatchedEvidenceIsRejectedNotApplied()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Ack()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("CompletionRejected"));
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.AdapterAcknowledged, default)));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds().Count(k => k.Contains("CompletionRejected")), Is.EqualTo(2));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void PublicationsAreValidatedAgainstTheirContract()
    {
        var fixture = new KernelFixture();

        var undeclared = fixture.Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("bogus", FieldValue.Of(1L)) })), EventCausation.None));
        Assert.That(undeclared, Is.EqualTo(PublicationAnswer.Accepted), "refusal is contract-level, at adoption");
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("ContractViolationOrUnknownSource"));

        fixture.Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of("not-a-number")) })), EventCausation.None));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds().Count(k => k.Contains("ContractViolationOrUnknownSource")), Is.EqualTo(2));
        Assert.That(fixture.TraceKinds(), Has.None.StartsWith("SourcePublicationAdopted"), "an invalid publication never partially swaps");
    }

    [Test]
    public void OtherRequestsPublicationsStillContaminateTheActiveEffect()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.PublishInventory(5, EventCausation.OfRequest(new RequestId("someone-else")));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("ContaminationObserved"));

        var own = new KernelFixture();
        own.Submit("r1");
        own.AdvanceUntilIdle();
        own.PublishInventory(5, EventCausation.OfRequest(new RequestId("r1")));
        own.AdvanceUntilIdle();
        Assert.That(own.TraceKinds(), Has.None.StartsWith("ContaminationObserved"));
    }

    [Test]
    public void HiddenChildrenNeverContributeToVisibleCounts()
    {
        var fixture = new KernelFixture(start: false);
        var childCount = new RecordedPredicateRef(new RecordedPredicateId("childCount"), new ContractVersion(1, 0));
        var childCountDefinition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new CountExpression(new FieldPath("nodes/save/children"), ComparisonOperator.Ge, 1)) }));

        fixture.Runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("hidden-child"), NodeRole.Container, new AuthorKey("save"), ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden));
        fixture.Runtime.Start(fixture.Executor);

        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(childCount, childCountDefinition) }), KernelFixture._agent, observer));
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Results!.Value.Single().Outcome, Is.EqualTo(PredicateEvaluationOutcome.False), "the hidden child is invisible to the count");
    }

    [Test]
    public void AWaitArmedPastItsDeadlineResolvesImmediately()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: fixture.LogicalNow - 1, observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.TimedOut));
    }

    [Test]
    public void LateControlOperationsAfterTeardownGetExplicitAnswers()
    {
        var fixture = new KernelFixture();
        fixture.Runtime.Control.TearDownIncarnation();
        fixture.AdvanceUntilIdle();

        var registration = new RecordingRegistrationObserver();
        fixture.Runtime.Registry.Register(new NodeRegistration(new AuthorKey("late"), NodeRole.Button, null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden), registration);
        var wait = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: 1000, wait);
        fixture.AdvanceUntilIdle();

        Assert.That(registration.Receipt!.Succeeded, Is.False);
        Assert.That(registration.Receipt!.FailureCode, Is.EqualTo("TornDown"));
        Assert.That(wait.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.Faulted));
    }

    [Test]
    public void TheTraceRingNeverExceedsItsConfiguredCapacity()
    {
        var fixture = new KernelFixture(traceCapacity: 4);
        for (var i = 0; i < 12; i++)
        {
            fixture.PublishInventory(i);
            fixture.Advance();
        }

        Assert.That(fixture.Runtime.Trace.Snapshot().Length, Is.LessThanOrEqualTo(4));
        Assert.That(fixture.Runtime.Trace.TotalDropped, Is.GreaterThan(0));
    }
}
