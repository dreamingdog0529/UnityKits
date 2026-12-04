using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

public sealed class ReviewRegressionTests
{
    private const string AcknowledgedProfile = "AdapterAcknowledged";

    private static CompletionEvidence Ack() => new(AcknowledgedProfile, CompletionEvidenceKind.AdapterAcknowledged);

    private static CompletionEvidence Applied() => new(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied);

    [Test]
    public void AnAcknowledgedCompletionNeverImpliesTheFence()
    {
        var fixture = new KernelFixture(invokeProfile: AcknowledgedProfile);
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
        var fixture = new KernelFixture(recorder: coordinator);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()), ImmutableArray.CreateRange(new[] { new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey("save"), InvocationPayload.Empty) }));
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
        var fixture = new KernelFixture(recorder: coordinator);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        var evidence = coordinator.Admissions.Single();
        Assert.That(evidence.OperationId, Is.EqualTo(new OperationId("r1")));
        Assert.That(evidence.LogicalOrder, Is.EqualTo(1L));
        Assert.That(evidence.ResolvedTarget.AuthorKey, Is.EqualTo("save"));
        Assert.That(evidence.Context.Principal, Is.EqualTo(KernelFixture._agent));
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

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture.AppliedProfile, CompletionEvidenceKind.AdapterAcknowledged)));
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

        var undeclared = fixture.Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("bogus", FieldValue.Of(1L)) })), EventCausation.None));
        Assert.That(undeclared, Is.EqualTo(PublicationAnswer.Accepted), "refusal is contract-level, at adoption");
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("ContractViolationOrUnknownSource"));

        fixture.Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of("not-a-number")) })), EventCausation.None));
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

        fixture.PublishInventory(5, EventCausation.OfOperation(new OperationId("someone-else")));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("ContaminationObserved"));

        var own = new KernelFixture();
        own.Submit("r1");
        own.AdvanceUntilIdle();
        own.PublishInventory(5, EventCausation.OfOperation(new OperationId("r1")));
        own.AdvanceUntilIdle();
        Assert.That(own.TraceKinds(), Has.None.StartsWith("ContaminationObserved"));
    }

    [Test]
    public void HiddenChildrenNeverContributeToVisibleCounts()
    {
        var fixture = new KernelFixture(start: false);
        var childCount = new RecordedPredicateDescriptor("childCount");
        var childCountDefinition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new CountExpression(new FieldPath("nodes/save/children"), ComparisonOperator.Ge, 1)) }));

        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("hidden-child", NodeRole.Container, "save", ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden));
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(childCount, childCountDefinition) }), KernelFixture._agent, observer));
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Results!.Value.Single().Outcome, Is.EqualTo(PredicateEvaluationOutcome.False), "the hidden child is invisible to the count");
    }

    [Test]
    public void AWaitArmedPastItsDeadlineResolvesImmediately()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: fixture.LogicalNow - 1, observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.TimedOut));
    }

    [Test]
    public void LateControlOperationsAfterTeardownGetExplicitAnswers()
    {
        var fixture = new KernelFixture();
        fixture.Kernel.TearDown();
        fixture.AdvanceUntilIdle();

        var registration = new RecordingRegistrationObserver();
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("late", NodeRole.Button, null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden), registration);
        var wait = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: 1000, wait);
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

        Assert.That(fixture.Kernel.Diagnostics.Trace.Snapshot().Length, Is.LessThanOrEqualTo(4));
        Assert.That(fixture.Kernel.Diagnostics.Trace.TotalDropped, Is.GreaterThan(0));
    }
}
