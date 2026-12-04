using System.Linq;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class EvidenceShapeTests
{
    [Test]
    public void E2PlusUndispatchedE4IsTerminalWithoutEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Terminal("r1", InteractionOutcome.Rejected).Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Rejected));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2E3E4IsTheNormalReplayableShape()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2OnlyIsAdmittedOnlyAndEvidenceIncomplete()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
    }

    [Test]
    public void OrphanEffectAndTerminalCheckpointsSurfaceAsAnR1Violation()
    {
        var orphanDispatch = new EvidenceFixture().Open().Dispatch("ghost").Build();
        Assert.That(EvidenceRules.CheckStructure(orphanDispatch).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("SideEffectDispatched without a preceding Admitted")), Is.True);
        Assert.That(EvidenceRules.ClassifyInteractions(orphanDispatch), Is.Empty, "classification is one result per Admitted; an orphan dispatch is not an interaction");

        var orphanTerminal = new EvidenceFixture().Open().Terminal("ghost", InteractionOutcome.Rejected).Build();
        Assert.That(EvidenceRules.CheckStructure(orphanTerminal).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("Terminal without a preceding Admitted")), Is.True);
        Assert.That(EvidenceRules.ClassifyInteractions(orphanTerminal), Is.Empty, "an orphan terminal is a violation, not an accepted interaction");

        var mixed = new EvidenceFixture().Open().Admit("r1").Dispatch("ghost").Terminal("ghost2", InteractionOutcome.Rejected).Build();
        Assert.That(EvidenceRules.ClassifyInteractions(mixed).Length, Is.EqualTo(1), "only the real Admitted produces a classification");
    }

    [Test]
    public void WaitResolutionBeforeItsPreparationIsRejected()
    {
        var facts = new EvidenceFixture().Open().Resolve("op1", PredicateResolution.Satisfied).Arm("op1").Build();

        var violations = EvidenceRules.CheckStructure(facts);
        Assert.That(violations.Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("precedes its PredicateArmed")), Is.True, "a PredicateResolved must come after its PredicateArmed in the stream");
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void E2E3WithoutE4IsOutcomeUnknownAndStopsStrictReplayBeforeTheEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.DispatchedWithoutTerminal));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);
    }
}
