using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters.Tests;

public sealed class EffectProtocolTests
{
    [Test]
    public void PermitTokensAreOpaqueEqualityValues()
    {
        Assert.That(SdkTestData.Permit(), Is.EqualTo(SdkTestData.Permit()));
        Assert.That(SdkTestData.Permit(nonce: 2), Is.Not.EqualTo(SdkTestData.Permit(nonce: 1)));
        Assert.That(new SideEffectPermitToken(SdkTestData.Request("r1"), new RuntimeIncarnationId("other"), 1), Is.Not.EqualTo(SdkTestData.Permit()), "a token is incarnation-scoped; stale-incarnation tokens never match");
        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectPermitToken(default, SdkTestData.Incarnation, 1));
    }

    [Test]
    public void AdoptionIsAdoptedOrRefusedWithAStableCode()
    {
        Assert.That(SideEffectAdoption.Adopted.IsAdopted, Is.True);
        AssertEx.Throws<InvalidOperationException>(() => _ = SideEffectAdoption.Adopted.RefusalCode);

        var refused = SideEffectAdoption.Refused(new OutcomeReason("TargetGone"));
        Assert.That(refused.IsAdopted, Is.False);
        Assert.That(refused.RefusalCode, Is.EqualTo(new OutcomeReason("TargetGone")));
        AssertEx.Throws<ArgumentException>(() => SideEffectAdoption.Refused(default));
    }

    [Test]
    public void ResolutionsCarryExactlyTheirKindsMaterial()
    {
        var succeeded = SideEffectResolution.Succeeded(SdkTestData.Completion);
        Assert.That(succeeded.CompletionEvidence, Is.SameAs(SdkTestData.Completion));
        AssertEx.Throws<InvalidOperationException>(() => _ = succeeded.FaultCode);

        var faulted = SideEffectResolution.Faulted(new OutcomeReason("AppFault"));
        AssertEx.Throws<InvalidOperationException>(() => _ = faulted.CompletionEvidence);

        var cancelled = SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored");
        Assert.That(cancelled.CancellationPhase, Is.EqualTo(CancellationPhase.DuringEffect));
        Assert.That(cancelled.CancellationDisposition, Is.EqualTo("Honored"));
    }

    [Test]
    public void AnAdoptedEffectCannotCancelBeforeEffect()
    {
        AssertEx.Throws<ArgumentException>(() => SideEffectResolution.Cancelled(CancellationPhase.BeforeEffect, "Honored"));
    }

    [Test]
    public void CompletionsBindAPermitAndOrderedContinuations()
    {
        var completion = new SideEffectCompletion(SdkTestData.Permit(), SideEffectResolution.Succeeded(SdkTestData.Completion), ImmutableArray.CreateRange(new[] { new ContinuationRequest(SdkTestData.Capability, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) }));
        Assert.That(completion.Continuations.Length, Is.EqualTo(1));

        var withoutContinuations = new SideEffectCompletion(SdkTestData.Permit(), SideEffectResolution.Faulted(new OutcomeReason("AppFault")));
        Assert.That(withoutContinuations.Continuations, Is.EqualTo(ImmutableArray<ContinuationRequest>.Empty));

        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectCompletion(default, SideEffectResolution.Faulted(new OutcomeReason("AppFault"))));
    }

    [Test]
    public void SideEffectRequestsRequireEveryComponent()
    {
        var request = new SideEffectRequest(SdkTestData.Invocation, InvocationPayload.Empty, SdkTestData.Node(1), SdkTestData.Permit(), SdkTestData.Applied);
        Assert.That(request.Profile, Is.EqualTo(SdkTestData.Applied));

        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectRequest(SdkTestData.Invocation, InvocationPayload.Empty, default, SdkTestData.Permit(), SdkTestData.Applied));
        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectRequest(SdkTestData.Invocation, InvocationPayload.Empty, SdkTestData.Node(1), default, SdkTestData.Applied));
    }
}
