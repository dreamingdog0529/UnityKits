using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters.Tests;

public sealed class EffectProtocolTests
{
    [Test]
    public void ResolutionsCarryExactlyTheirKindsMaterial()
    {
        var accepted = SideEffectResolution.Accepted();
        Assert.That(accepted.Kind, Is.EqualTo(SideEffectResolutionKind.Accepted));
        AssertEx.Throws<InvalidOperationException>(() => _ = accepted.CompletionEvidence);
        AssertEx.Throws<InvalidOperationException>(() => _ = accepted.FaultCode);
        AssertEx.Throws<InvalidOperationException>(() => _ = accepted.CancellationPhase);

        var rejected = SideEffectResolution.Rejected(new OutcomeReason("TargetGone"));
        Assert.That(rejected.Kind, Is.EqualTo(SideEffectResolutionKind.Rejected));
        Assert.That(rejected.FaultCode, Is.EqualTo(new OutcomeReason("TargetGone")));
        AssertEx.Throws<InvalidOperationException>(() => _ = rejected.CompletionEvidence);
        AssertEx.Throws<ArgumentException>(() => SideEffectResolution.Rejected(default));

        var succeeded = SideEffectResolution.Succeeded(SdkTestData.Completion);
        Assert.That(succeeded.CompletionEvidence, Is.SameAs(SdkTestData.Completion));
        AssertEx.Throws<InvalidOperationException>(() => _ = succeeded.FaultCode);

        var faulted = SideEffectResolution.Faulted(new OutcomeReason("AppFault"));
        Assert.That(faulted.FaultCode, Is.EqualTo(new OutcomeReason("AppFault")));
        AssertEx.Throws<InvalidOperationException>(() => _ = faulted.CompletionEvidence);
        AssertEx.Throws<ArgumentException>(() => SideEffectResolution.Faulted(default));

        var cancelled = SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored");
        Assert.That(cancelled.CancellationPhase, Is.EqualTo(CancellationPhase.DuringEffect));
        Assert.That(cancelled.CancellationDisposition, Is.EqualTo("Honored"));
    }

    [Test]
    public void SideEffectResultsConvertToExpectedResolutions()
    {
        Assert.That(SideEffectResult.Accepted().ToResolution().Kind, Is.EqualTo(SideEffectResolutionKind.Accepted));
        Assert.That(SideEffectResult.Completed(SdkTestData.Completion).ToResolution().CompletionEvidence, Is.SameAs(SdkTestData.Completion));
        Assert.That(SideEffectResult.Observed().ToResolution().CompletionEvidence.Kind, Is.EqualTo(CompletionEvidenceKind.AdapterAcknowledged));
        Assert.That(SideEffectResult.Rejected(new OutcomeReason("Busy")).ToResolution().Kind, Is.EqualTo(SideEffectResolutionKind.Rejected));
        Assert.That(SideEffectResult.Failed(new OutcomeReason("AppFault")).ToResolution().Kind, Is.EqualTo(SideEffectResolutionKind.Faulted));
        Assert.That(default(SideEffectResult).ToResolution().Kind, Is.EqualTo(SideEffectResolutionKind.Succeeded));
    }

    [Test]
    public void AnAcceptedEffectCannotCancelBeforeEffect()
    {
        AssertEx.Throws<ArgumentException>(() => SideEffectResolution.Cancelled(CancellationPhase.BeforeEffect, "Honored"));
    }

    [Test]
    public void CompletionsBindAnOperationAndOrderedContinuations()
    {
        var completion = new SideEffectCompletion(SdkTestData.Operation("op-1"), SideEffectResolution.Succeeded(SdkTestData.Completion), ImmutableArray.CreateRange(new[] { new ContinuationRequest(SdkTestData.Capability, TargetReference.ForKey("save"), InvocationPayload.Empty) }));
        Assert.That(completion.OperationId, Is.EqualTo(SdkTestData.Operation("op-1")));
        Assert.That(completion.Continuations.Length, Is.EqualTo(1));

        var withoutContinuations = new SideEffectCompletion(SdkTestData.Operation("op-1"), SideEffectResolution.Faulted(new OutcomeReason("AppFault")));
        Assert.That(withoutContinuations.Continuations, Is.EqualTo(ImmutableArray<ContinuationRequest>.Empty));

        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectCompletion(default, SideEffectResolution.Faulted(new OutcomeReason("AppFault"))));
        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectCompletion(SdkTestData.Operation("op-1"), SideEffectResolution.Accepted()));
        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectCompletion(SdkTestData.Operation("op-1"), SideEffectResolution.Rejected(new OutcomeReason("Busy"))));
    }

    [Test]
    public void SideEffectRequestsRequireEveryComponent()
    {
        var request = new SideEffectRequest(SdkTestData.Operation("op-1"), SdkTestData.Invocation, InvocationPayload.Empty, SdkTestData.Node("node-1"), SdkTestData.Applied);
        Assert.That(request.OperationId, Is.EqualTo(SdkTestData.Operation("op-1")));
        Assert.That(request.Profile, Is.EqualTo(SdkTestData.Applied));
        Assert.That(request.ProfileVersion, Is.EqualTo(ContractGrammar.DefaultVersion));

        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectRequest(default, SdkTestData.Invocation, InvocationPayload.Empty, SdkTestData.Node("node-1"), SdkTestData.Applied));
        AssertEx.Throws<ArgumentException>(() => _ = new SideEffectRequest(SdkTestData.Operation("op-1"), SdkTestData.Invocation, InvocationPayload.Empty, default, SdkTestData.Applied));
    }
}
