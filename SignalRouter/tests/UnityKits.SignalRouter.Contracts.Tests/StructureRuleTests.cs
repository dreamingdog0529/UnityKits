using System;
using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class StructureRuleTests
{
    private static readonly string[] _expected = new[] { "RecordingOpened", "Admitted", "SideEffectDispatched", "Terminal", "ExternalMutationBarrier", "PredicateArmed", "PredicateResolved", "RecordingClosed", "AssertionEvaluated" };

    [Test]
    public void R1IncompleteShapeInsideACompletedCloseBarsCompleted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Close().Build();

        var violations = EvidenceRules.CheckStructure(facts);
        Assert.That(violations.Any(v => v.Rule == ShapeRule.R1), Is.True);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void R1UnmatchedPredicateArmedForcesIncompleteOrInterrupted()
    {
        var facts = new EvidenceFixture().Open().Arm("op1").Close().Build();

        var violations = EvidenceRules.CheckStructure(facts);
        Assert.That(violations.Any(v => v.Rule == ShapeRule.R1 && Equals(v.Operation, TestData.Operation("op1"))), Is.True);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void R1FlagsDuplicateOrphanAndOutOfOrderCheckpoints()
    {
        var duplicateDispatch = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();
        Assert.That(EvidenceRules.CheckStructure(duplicateDispatch).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("Duplicate")), Is.True);

        var orphanTerminal = new EvidenceFixture().Open().Terminal("ghost", InteractionOutcome.Rejected).Build();
        Assert.That(EvidenceRules.CheckStructure(orphanTerminal).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("without a preceding Admitted")), Is.True);
        Assert.That(EvidenceRules.ClassifyInteractions(orphanTerminal), Is.Empty, "an orphan checkpoint is a violation, never an admitted interaction");

        var outOfOrder = new EvidenceFixture().Open().Append(sequence => EvidenceCheckpoint.Dispatched(sequence, TestData.Operation("r1"), 1, 1, TestData.Content("before-r1"), reusedCheckpointBlob: false)).Admit("r1").Build();
        Assert.That(EvidenceRules.CheckStructure(outOfOrder).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("out of order")), Is.True);
    }

    [Test]
    public void R1FlagsATerminalWhoseDispatchFlagDisagreesWithSideEffectDispatchedPresence()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Append(sequence => EvidenceCheckpoint.Terminal(sequence, TestData.Operation("r1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, TestData.Content("after-r1"), completionEvidence: TestData.Completion())).Build();

        Assert.That(EvidenceRules.CheckStructure(facts).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("dispatch flag")), Is.True);
    }

    [Test]
    public void R1FlagsLogicalOrderInversionsAndMismatches()
    {
        var invertedAdmissions = new EvidenceFixture().Open().Admit("a", order: 5).Admit("b", order: 3).Build();
        Assert.That(EvidenceRules.CheckStructure(invertedAdmissions).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("Admitted checkpoints out of logical order")), Is.True);

        var mismatchedDispatch = new EvidenceFixture().Open().Admit("a", order: 1).Append(sequence => EvidenceCheckpoint.Dispatched(sequence, TestData.Operation("a"), 9, 1, TestData.Content("before-a"), reusedCheckpointBlob: false)).Build();
        Assert.That(EvidenceRules.CheckStructure(mismatchedDispatch).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("SideEffectDispatched logical order disagrees")), Is.True);
    }

    [Test]
    public void R1FlagsAResolutionPrecedingItsArming()
    {
        var facts = new EvidenceFixture().Open().Resolve("op1", PredicateResolution.Satisfied).Arm("op1").Build();

        Assert.That(EvidenceRules.CheckStructure(facts).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("precedes its PredicateArmed")), Is.True);
    }

    [Test]
    public void R2NoControlLaneCheckpointKindExists()
    {
        Assert.That(Enum.GetNames<CheckpointKind>(), Is.EqualTo(_expected));
    }

    [Test]
    public void R3ContinuationCommitmentsResolveToChildChains()
    {
        var commitment = new PendingContinuation(0, TestData.SemanticDigest("child"));
        var link = new ContinuationLink(TestData.Operation("parent"), 0, TestData.SemanticDigest("child"));

        var resolved = new EvidenceFixture().Open().Admit("parent").Dispatch("parent").Terminal("parent", InteractionOutcome.Succeeded, continuations: ImmutableArray.CreateRange(new[] { commitment })).Admit("child", Causality.OfContinuation(link)).Dispatch("child").Terminal("child", InteractionOutcome.Succeeded).Close().Build();
        Assert.That(EvidenceRules.CheckStructure(resolved).Any(v => v.Rule == ShapeRule.R3), Is.False);
        Assert.That(EvidenceRules.ClassifySession(resolved).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void R3UnresolvedCommitmentsBlockCompleted()
    {
        var commitment = new PendingContinuation(0, TestData.SemanticDigest("child"));
        var facts = new EvidenceFixture().Open().Admit("parent").Dispatch("parent").Terminal("parent", InteractionOutcome.Succeeded, continuations: ImmutableArray.CreateRange(new[] { commitment })).Close().Build();

        Assert.That(EvidenceRules.CheckStructure(facts).Any(v => v.Rule == ShapeRule.R3 && v.Description.Contains("Unresolved")), Is.True);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void R3FlagsAChildAdmittedBeforeItsParentTerminal()
    {
        var commitment = new PendingContinuation(0, TestData.SemanticDigest("child"));
        var link = new ContinuationLink(TestData.Operation("parent"), 0, TestData.SemanticDigest("child"));
        var facts = new EvidenceFixture().Open().Admit("parent").Dispatch("parent").Admit("child", Causality.OfContinuation(link)).Dispatch("child").Terminal("child", InteractionOutcome.Succeeded).Terminal("parent", InteractionOutcome.Succeeded, continuations: ImmutableArray.CreateRange(new[] { commitment })).Build();

        Assert.That(EvidenceRules.CheckStructure(facts).Any(v => v.Rule == ShapeRule.R3 && v.Description.Contains("before its parent terminal")), Is.True);
    }

    [Test]
    public void R3FlagsSemanticDigestMismatchAndOrphanChildren()
    {
        var commitment = new PendingContinuation(0, TestData.SemanticDigest("expected"));
        var wrongLink = new ContinuationLink(TestData.Operation("parent"), 0, TestData.SemanticDigest("actual"));
        var mismatch = new EvidenceFixture().Open().Admit("parent").Dispatch("parent").Terminal("parent", InteractionOutcome.Succeeded, continuations: ImmutableArray.CreateRange(new[] { commitment })).Admit("child", Causality.OfContinuation(wrongLink)).Dispatch("child").Terminal("child", InteractionOutcome.Succeeded).Build();
        Assert.That(EvidenceRules.CheckStructure(mismatch).Any(v => v.Rule == ShapeRule.R3 && v.Description.Contains("semantic digest mismatch")), Is.True);

        var orphanLink = new ContinuationLink(TestData.Operation("nobody"), 3, TestData.SemanticDigest("x"));
        var orphan = new EvidenceFixture().Open().Admit("child", Causality.OfContinuation(orphanLink)).Dispatch("child").Terminal("child", InteractionOutcome.Succeeded).Build();
        Assert.That(EvidenceRules.CheckStructure(orphan).Any(v => v.Rule == ShapeRule.R3 && v.Description.Contains("without a matching commitment")), Is.True);
    }

    [Test]
    public void R4EveryCheckpointKindIsComparisonBearing()
    {
        Assert.That(EvidenceRules.ComparisonBearingCheckpointKinds, Is.EquivalentTo(Enum.GetValues<CheckpointKind>()));
    }

    [Test]
    public void R5AssertionsAreClosureFree()
    {
        var facts = new EvidenceFixture().Open().Assertion(PredicateEvaluationOutcome.Satisfied, "a1").Assertion(PredicateEvaluationOutcome.False, "a2").Assertion(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Redacted), "a3").Close().Build();

        Assert.That(EvidenceRules.CheckStructure(facts), Is.Empty);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }
}
