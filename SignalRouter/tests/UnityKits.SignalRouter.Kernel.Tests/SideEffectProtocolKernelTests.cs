using System;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Tests;

public sealed class EffectProtocolKernelTests
{
    private static CompletionEvidence Applied() => new(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied);

    [Test]
    public void AnExplicitFencePrecedingCompletionIsAccepted()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.Executor.FenceLast();
        fixture.Advance();
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("SideEffectFenceReached"));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void DuplicateCompletionsAreRejectedAndTraced()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        var operationId = fixture.Executor.Requests.Single().OperationId;

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));

        fixture.Executor.Sink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Faulted(new OutcomeReason("Late"))));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the late duplicate never alters interaction state");
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("CompletionRejected"));
    }

    [Test]
    public void UnknownOperationsAreRejectedAndTraced()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        var unknown = new OperationId("unknown-operation");
        fixture.Executor.Sink.ReportCompletion(new SideEffectCompletion(unknown, SideEffectResolution.Succeeded(Applied())));
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending));
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("CompletionRejected"));
    }

    [Test]
    public void DuplicateFencesAreRejected()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.Executor.FenceLast();
        fixture.Executor.FenceLast();
        fixture.Advance();
        Assert.That(fixture.TraceKinds().Count(kind => kind.StartsWith("SideEffectFenceReached", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("FenceRejected"));
    }
}
