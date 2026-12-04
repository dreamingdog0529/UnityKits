using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters.Tests;

public sealed class AdvanceAndIngressTests
{
    [Test]
    public void AdvanceBudgetRequiresTurnsAndDefaultsPhase()
    {
        var budget = new AdvanceBudget(8, deadline: 1000, new LogicalTime(50), FramePhase.Update);
        Assert.That(budget.MaxTurns, Is.EqualTo(8));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = new AdvanceBudget(0, 1000, new LogicalTime(50), FramePhase.Update));

        var defaulted = new AdvanceBudget(8, 1000, new LogicalTime(50), default);
        Assert.That(defaulted.FramePhase, Is.EqualTo(FramePhase.Update));
    }

    [Test]
    public void AdvanceReportsRejectNegativeCountsAndDefaultAwaitedPhases()
    {
        var report = new AdvanceReport(turnsExecuted: 3, workRemaining: true, controlQueueDepth: 1, sourcePublicationQueueDepth: 0, mutationQueueDepth: 2, awaitingAdapterCompletion: true, awaitingFramePhase: FramePhase.LateUpdate);
        Assert.That(report.AwaitingFramePhase, Is.EqualTo(FramePhase.LateUpdate));

        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = new AdvanceReport(-1, false, 0, 0, 0, false, null));
        AssertEx.Throws<ArgumentException>(() => _ = new AdvanceReport(0, false, 0, 0, 0, false, default(FramePhase)));
    }

    [Test]
    public void LogicalTimeIsComparable()
    {
        Assert.That(new LogicalTime(1), Is.LessThan(new LogicalTime(2)));
        Assert.That(new LogicalTime(2) >= new LogicalTime(2), Is.True);
    }

    [Test]
    public void InvocationRequestsCarryPayloadAndContext()
    {
        var request = new InvocationRequest(SdkTestData.Capability, TargetReference.ForKey("save"), InvocationPayload.Empty, SdkTestData.Context, SdkTestData.Operation("op-1"), observer: null);
        Assert.That(request.Observer, Is.Null);
        Assert.That(request.OperationId, Is.EqualTo(SdkTestData.Operation("op-1")));
        AssertEx.Throws<ArgumentException>(() => _ = new InvocationRequest(default, TargetReference.ForKey("save"), InvocationPayload.Empty, SdkTestData.Context, SdkTestData.Operation("op-1"), null));
        AssertEx.Throws<ArgumentException>(() => _ = new InvocationRequest(SdkTestData.Capability, TargetReference.ForKey("save"), InvocationPayload.Empty, SdkTestData.Context, default(OperationId), null));
    }

    [Test]
    public void SourceDocumentsHaveUniqueFieldsAndPublicationsCarryCausation()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(1L)), new NamedField("count", FieldValue.Of(2L)) })));

        var publication = new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(1L)) })), EventCausation.OfOperation(SdkTestData.Operation("op-1")));
        Assert.That(publication.Causation.Kind, Is.EqualTo(EventCausationKind.Operation));
    }

    [Test]
    public void ObservedExternalReportsRequireASourceHint()
    {
        var report = new ObservedExternalReport("native-toggle", SdkTestData.Node("node-4"), null);
        Assert.That(report.AuthorKey, Is.Null);
        AssertEx.Throws<ArgumentNullException>(() => _ = new ObservedExternalReport(null!, null, null));
    }

    [Test]
    public void RegistrationReceiptsCarryStableCodesOnly()
    {
        var success = RegistrationReceipt.Success(SdkTestData.Node("node-1"));
        Assert.That(success.Succeeded, Is.True);
        Assert.That(success.FailureCode, Is.Null);

        var failure = RegistrationReceipt.Failure("DuplicateAuthorKey");
        Assert.That(failure.Succeeded, Is.False);
        Assert.That(failure.Node, Is.Null);
        AssertEx.Throws<ArgumentException>(() => RegistrationReceipt.Failure("free text"));
    }
}
