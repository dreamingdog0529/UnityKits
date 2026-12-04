using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class OutcomeTaxonomyTests
{
    private static readonly string[] _expected9 = new[] { "Succeeded", "Failed" };
    private static readonly string[] _expected8 = new[] { "BeforeEffect", "DuringEffect", "AfterEffect" };
    private static readonly string[] _expected7 = new[] { "Satisfied", "False", "TimedOut", "Unknown" };
    private static readonly string[] _expected6 = new[] { "Satisfied", "False", "Unevaluable" };
    private static readonly string[] _expected5 = new[] { "Satisfied", "TimedOut", "Cancelled", "Faulted", "Unknown" };
    private static readonly string[] _expected4 = new[] { "Pending", "Terminal", "RuntimeUnavailable", "OutcomeUnknown" };
    private static readonly string[] _expected3 = new[] { "Succeeded", "Rejected", "Faulted", "Cancelled", "OutcomeUnknown" };
    private static readonly string[] _expected2 = new[] { "Equal", "Diverged", "Incomparable" };
    private static readonly string[] _expected = new[] { "Completed", "Incomplete", "Interrupted", "OpenFailed" };

    [Test]
    public void InteractionOutcomesMatchTheSpecTable()
    {
        Assert.That(Enum.GetNames<InteractionOutcome>(), Is.EqualTo(_expected3));
    }

    [Test]
    public void RecordingOutcomesMatchTheSpecTable()
    {
        Assert.That(Enum.GetNames<RecordingOutcomeKind>(), Is.EqualTo(_expected));
    }

    [Test]
    public void ReplayComparisonOutcomesMatchTheSpecTable()
    {
        Assert.That(Enum.GetNames<ComparisonOutcomeKind>(), Is.EqualTo(_expected2));
    }

    [Test]
    public void QueryAnswersMatchTheSpecTable()
    {
        Assert.That(Enum.GetNames<QueryAnswerKind>(), Is.EqualTo(_expected4));
    }

    [Test]
    public void IncompleteRequiresAReasonAndOthersRefuseOne()
    {
        AssertEx.Throws<ArgumentException>(() => RecordingOutcome.Incomplete(default));
        AssertEx.Throws<InvalidOperationException>(() => _ = RecordingOutcome.Completed.Reason);
        AssertEx.Throws<InvalidOperationException>(() => _ = RecordingOutcome.Interrupted.Reason);
        Assert.That(RecordingOutcome.Incomplete(OutcomeReason.SizeLimit).Reason, Is.EqualTo(OutcomeReason.SizeLimit));
    }

    [Test]
    public void IncomparableRequiresAReasonAndIsDistinctFromDiverged()
    {
        AssertEx.Throws<ArgumentException>(() => ComparisonResult.Incomparable(default));
        var incomparable = ComparisonResult.Incomparable(OutcomeReason.CancellationTiming);
        Assert.That(incomparable.IncomparableReason, Is.EqualTo(OutcomeReason.CancellationTiming));
        Assert.That(incomparable.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(incomparable.Kind, Is.Not.EqualTo(ComparisonOutcomeKind.Diverged));
    }

    [Test]
    public void RejectedQueryAnswersCarryTheirReasonAndOthersRefuseIt()
    {
        AssertEx.Throws<ArgumentException>(() => QueryAnswer.Rejected(default));
        var rejected = QueryAnswer.Rejected(OutcomeReason.CapacityExhausted);
        Assert.That(rejected.Kind, Is.EqualTo(QueryAnswerKind.Terminal));
        Assert.That(rejected.TerminalOutcome, Is.EqualTo(InteractionOutcome.Rejected));
        Assert.That(rejected.RejectionReason, Is.EqualTo(OutcomeReason.CapacityExhausted));
        Assert.That(rejected, Is.Not.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Rejected)));
        Assert.That(rejected, Is.Not.EqualTo(QueryAnswer.Rejected(OutcomeReason.TargetNotFound)));
        AssertEx.Throws<InvalidOperationException>(() => _ = QueryAnswer.Terminal(InteractionOutcome.Rejected).RejectionReason);
        AssertEx.Throws<InvalidOperationException>(() => _ = QueryAnswer.Terminal(InteractionOutcome.Succeeded).RejectionReason);
        AssertEx.Throws<InvalidOperationException>(() => _ = QueryAnswer.Pending.RejectionReason);
    }

    [Test]
    public void QueryAnswersCannotFabricateATerminal()
    {
        AssertEx.Throws<InvalidOperationException>(() => _ = QueryAnswer.RuntimeUnavailable.TerminalOutcome);
        AssertEx.Throws<InvalidOperationException>(() => _ = QueryAnswer.OutcomeUnknown.TerminalOutcome);
        AssertEx.Throws<ArgumentException>(() => QueryAnswer.Terminal(InteractionOutcome.OutcomeUnknown));
    }

    [Test]
    public void PredicateVocabulariesMatchTheSpec()
    {
        Assert.That(Enum.GetNames<PredicateResolution>(), Is.EqualTo(_expected5));
        Assert.That(Enum.GetNames<PredicateEvaluationKind>(), Is.EqualTo(_expected6));
        Assert.That(Enum.GetNames<PostconditionResult>(), Is.EqualTo(_expected7));
        Assert.That(Enum.GetNames<CancellationPhase>(), Is.EqualTo(_expected8));
    }

    [Test]
    public void RecordingControlOutcomeIsSeparateFromArtifactStates()
    {
        Assert.That(Enum.GetNames<RecordingControlOutcome>(), Is.EqualTo(_expected9));
        Assert.That(typeof(RecordingControlOutcome), Is.Not.EqualTo(typeof(RecordingOutcomeKind)));
    }
}
