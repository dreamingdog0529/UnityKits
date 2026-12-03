using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class EffectProtocolKernelTests
{
    private static CompletionEvidence Applied() => new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void AnExplicitFencePrecedingCompletionIsAccepted()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        fixture.Executor.FenceLast();
        fixture.Advance();
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("EffectFenceReached"));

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
        var permit = fixture.Executor.Requests.Single().Permit;

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));

        fixture.Executor.Sink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Faulted(new OutcomeReason("Late"))));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the late duplicate never alters interaction state");
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("CompletionRejected"));
    }

    [Test]
    public void UnknownTokensAreRejectedAndTraced()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        var forged = new SideEffectPermitToken(new RequestId("r1"), fixture.Runtime.Incarnation, nonce: 999);
        fixture.Executor.Sink.ReportCompletion(new SideEffectCompletion(forged, SideEffectResolution.Succeeded(Applied())));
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
        Assert.That(fixture.TraceKinds().Count(kind => kind.StartsWith("EffectFenceReached", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("FenceRejected"));
    }
}
