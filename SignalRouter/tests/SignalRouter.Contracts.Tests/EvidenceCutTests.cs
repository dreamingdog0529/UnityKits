using System;
using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class EvidenceCutTests
{
    [Test]
    public void TerminalNeverRecordsOutcomeUnknown()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.OutcomeUnknown, sideEffectDispatched: false, TestData.Content("after")));
    }

    [Test]
    public void RejectedTerminalRequiresNoDispatchedEffectAndAReason()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Rejected, sideEffectDispatched: true, TestData.Content("after"), rejectionReason: OutcomeReason.OperationIdConflict));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Rejected, sideEffectDispatched: false, TestData.Content("after")));
    }

    [Test]
    public void FaultedRequiresAFaultCodeAndOnlyEvidenceUnavailableFaultsWithoutDispatch()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: false, TestData.Content("after"), faultCode: new OutcomeReason("AppFault")));

        var preEffectEvidenceFailure = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: false, TestData.Content("after"), faultCode: OutcomeReason.EvidenceUnavailable);
        Assert.That(preEffectEvidenceFailure.FaultCode, Is.EqualTo(OutcomeReason.EvidenceUnavailable));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.EvidenceUnavailable));
    }

    [Test]
    public void SucceededRequiresCompletionEvidenceAndOthersRefuseIt()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Rejected, sideEffectDispatched: false, TestData.Content("after"), rejectionReason: OutcomeReason.OperationIdConflict, completionEvidence: TestData.Completion()));
    }

    [Test]
    public void EveryTerminalCarriesAnAfterView()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Rejected, sideEffectDispatched: false, afterViewDigest: default, rejectionReason: OutcomeReason.OperationIdConflict));
    }

    [Test]
    public void CancelledRequiresConsistentCancellationEvidence()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Cancelled, sideEffectDispatched: false, TestData.Content("after")));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Cancelled, sideEffectDispatched: false, TestData.Content("after"), cancellation: TestData.Cancellation(CancellationPhase.DuringEffect)));
    }

    [Test]
    public void CancellationEvidenceEnforcesPhaseFlagConsistency()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(1, 2, CancellationPhase.BeforeEffect, "Honored", true, true));
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(1, 2, CancellationPhase.DuringEffect, "Honored", false, false));
        AssertEx.Throws<ArgumentException>(() => _ = new CancellationEvidence(3, 2, CancellationPhase.BeforeEffect, "Honored", false, false));
    }

    [Test]
    public void PostconditionFaultCouplingIsEnforced()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.Satisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, TestData.Content("after"), completionEvidence: TestData.Completion(), postcondition: PostconditionResult.False));

        var postconditionFault = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.TimedOut);
        Assert.That(postconditionFault.Postcondition, Is.EqualTo(PostconditionResult.TimedOut));
    }

    [Test]
    public void DuplicateContinuationOrdinalsAreRejected()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, TestData.Content("after"), completionEvidence: TestData.Completion(), continuations: ImmutableArray.CreateRange(new[] { new PendingContinuation(0, TestData.SemanticDigest("a")), new PendingContinuation(0, TestData.SemanticDigest("b")) })));
    }

    [Test]
    public void AdmissionCheckpointWithDisagreeingHalvesCannotReplay()
    {
        var invocation = TestData.Invocation("r1");
        var disagreeingArguments = TestData.Recorded("someone-else");

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Admitted(1, TestData.Operation("r1"), 1, TestData.SemanticDigest("r1"), invocation, disagreeingArguments, TestData.KeyedTarget("key-r1"), TestData.Context()));

        var agreeing = EvidenceCheckpoint.Admitted(1, TestData.Operation("r1"), 1, TestData.SemanticDigest("r1"), invocation, TestData.Recorded("r1"), TestData.KeyedTarget("key-r1"), TestData.Context());
        Assert.That(agreeing.Arguments, Is.EqualTo(TestData.Recorded("r1")));
    }

    [Test]
    public void ReservedPostconditionFailureCarriesOnlyItsStableDetail()
    {
        foreach (var detail in new[] { PostconditionResult.False, PostconditionResult.TimedOut, PostconditionResult.Unknown })
        {
            var checkpoint = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: detail);
            Assert.That(checkpoint.Postcondition, Is.EqualTo(detail), $"the reserved failure keeps its stable {detail} detail");
        }

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied, postcondition: PostconditionResult.Satisfied));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: OutcomeReason.CompletionPostconditionNotSatisfied));

        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Faulted, sideEffectDispatched: true, TestData.Content("after"), faultCode: new OutcomeReason("AppFault"), postcondition: PostconditionResult.False));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, TestData.Content("after"), completionEvidence: TestData.Completion(), postcondition: PostconditionResult.TimedOut));
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.Terminal(1, TestData.Operation("r1"), 1, InteractionOutcome.Rejected, sideEffectDispatched: false, TestData.Content("after"), rejectionReason: OutcomeReason.OperationIdConflict, postcondition: PostconditionResult.Unknown));
    }

    [Test]
    public void CloseRejectsTheDefaultReason()
    {
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.RecordingClosed(2, default, declaredEventCount: 2, TestData.Content("final"), ImmutableArray<Digest>.Empty));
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
        AssertEx.Throws<ArgumentException>(() => _ = EvidenceCheckpoint.ExternalMutationBarrier(9, 5, 4, 1, "hint", ImmutableArray<OperationId>.Empty));
    }

    [Test]
    public void ClosedSessionDeclaresAtLeastOpenAndCloseCheckpoints()
    {
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = EvidenceCheckpoint.RecordingClosed(2, RecordingCloseReason.Completed, declaredEventCount: 1, TestData.Content("final"), ImmutableArray<Digest>.Empty));
    }
}
