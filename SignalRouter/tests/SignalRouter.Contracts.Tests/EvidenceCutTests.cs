using System;
using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class EvidenceCutTests
{
    [Test]
    public void TerminalNeverRecordsOutcomeUnknown()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.OutcomeUnknown, effectPermitted: false, TestData.Content("after")));
    }

    [Test]
    public void RejectedTerminalRequiresNoPermittedEffectAndAReason()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Rejected, effectPermitted: true, TestData.Content("after"), rejectionReason: OutcomeReason.RequestIdConflict));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Rejected, effectPermitted: false, TestData.Content("after")));
    }

    [Test]
    public void FaultedRequiresAFaultCodeAndOnlyEvidenceUnavailableFaultsWithoutAPermit()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: false, TestData.Content("after"), faultCode: new OutcomeReason("AppFault")));

        var preEffectEvidenceFailure = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: false, TestData.Content("after"), faultCode: OutcomeReason.EvidenceUnavailable);
        Assert.That(preEffectEvidenceFailure.FaultCode, Is.EqualTo(OutcomeReason.EvidenceUnavailable));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.EvidenceUnavailable));
    }

    [Test]
    public void SucceededRequiresCompletionEvidenceAndOthersRefuseIt()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Succeeded, effectPermitted: true, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Rejected, effectPermitted: false, TestData.Content("after"), rejectionReason: OutcomeReason.RequestIdConflict, completionEvidence: TestData.Completion()));
    }

    [Test]
    public void EveryTerminalCarriesAnAfterView()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Rejected, effectPermitted: false, afterView: default, rejectionReason: OutcomeReason.RequestIdConflict));
    }

    [Test]
    public void CancelledRequiresConsistentCancellationEvidence()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Cancelled, effectPermitted: false, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Cancelled, effectPermitted: false, TestData.Content("after"), cancellation: TestData.Cancellation(CancellationPhase.DuringEffect)));
    }

    [Test]
    public void CancellationEvidenceEnforcesPhaseFlagConsistency()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(new LogicalOrder(1), new LogicalOrder(2), CancellationPhase.BeforeEffect, "Honored", true, true));
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(new LogicalOrder(1), new LogicalOrder(2), CancellationPhase.DuringEffect, "Honored", false, false));
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(new LogicalOrder(3), new LogicalOrder(2), CancellationPhase.BeforeEffect, "Honored", false, false));
    }

    [Test]
    public void PostconditionFaultCouplingIsEnforced()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.Satisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Succeeded, effectPermitted: true, TestData.Content("after"), completionEvidence: TestData.Completion(), postcondition: PostconditionResult.False));

        var postconditionFault = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.TimedOut);
        Assert.That(postconditionFault.Postcondition, Is.EqualTo(PostconditionResult.TimedOut));
    }

    [Test]
    public void DuplicateContinuationOrdinalsAreRejected()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Succeeded, effectPermitted: true, TestData.Content("after"), completionEvidence: TestData.Completion(), continuations: ImmutableArray.CreateRange(new[] { new ContinuationCommitment(0, TestData.Fingerprint("a")), new ContinuationCommitment(0, TestData.Fingerprint("b")) })));
    }

    [Test]
    public void AdmissionCutWithDisagreeingHalvesCannotReplay()
    {
        var invocation = TestData.Invocation("r1");
        var disagreeingArguments = TestData.Recorded("someone-else");

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.AdmissionCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), TestData.Fingerprint("r1"), invocation, disagreeingArguments, TestData.KeyedTarget("key-r1"), TestData.Envelope()));

        var agreeing = EvidenceCut.AdmissionCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), TestData.Fingerprint("r1"), invocation, TestData.Recorded("r1"), TestData.KeyedTarget("key-r1"), TestData.Envelope());
        Assert.That(agreeing.Arguments, Is.EqualTo(TestData.Recorded("r1")));
    }

    [Test]
    public void ReservedPostconditionFailureCarriesOnlyItsStableDetail()
    {
        foreach (var detail in new[] { PostconditionResult.False, PostconditionResult.TimedOut, PostconditionResult.Unknown })
        {
            var cut = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: detail);
            Assert.That(cut.Postcondition, Is.EqualTo(detail), $"the reserved failure keeps its stable {detail} detail");
        }

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.Satisfied));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Faulted, effectPermitted: true, TestData.Content("after"), faultCode: new OutcomeReason("AppFault"), postcondition: PostconditionResult.False));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Succeeded, effectPermitted: true, TestData.Content("after"), completionEvidence: TestData.Completion(), postcondition: PostconditionResult.TimedOut));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.TerminalCut(new EvidenceSequence(1), TestData.Request("r1"), new LogicalOrder(1), InteractionOutcome.Rejected, effectPermitted: false, TestData.Content("after"), rejectionReason: OutcomeReason.RequestIdConflict, postcondition: PostconditionResult.Unknown));
    }

    [Test]
    public void CloseRejectsTheDefaultReason()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.RecordingClosed(new EvidenceSequence(2), default, declaredEventCount: 2, TestData.Content("final"), ImmutableArray<ContentId>.Empty));
        Assert.That(default(RecordingCloseReason).IsDefault, Is.True);
    }

    [Test]
    public void CloseReasonPairsIncompleteWithAReason()
    {
        AssertEx.Throws<ArgumentException>(() => RecordingCloseReason.Incomplete(default));
        AssertEx.Throws<InvalidOperationException>(() => _ = RecordingCloseReason.Completed.Reason);
        Assert.That(RecordingCloseReason.Incomplete(OutcomeReason.SinkFault).Reason, Is.EqualTo(OutcomeReason.SinkFault));
    }

    [Test]
    public void ContaminationIntervalCannotEndBeforeItBegins()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCut.ExternalMutationBarrier(new EvidenceSequence(9), new EvidenceSequence(5), new EvidenceSequence(4), new SourceRevision(1), "hint", ImmutableArray<RequestId>.Empty));
    }

    [Test]
    public void ClosedArtifactDeclaresAtLeastOpenAndCloseCuts()
    {
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = EvidenceCut.RecordingClosed(new EvidenceSequence(2), RecordingCloseReason.Completed, declaredEventCount: 1, TestData.Content("final"), ImmutableArray<ContentId>.Empty));
    }
}
