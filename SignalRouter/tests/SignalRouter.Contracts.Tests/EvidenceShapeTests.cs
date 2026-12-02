using System.Linq;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class EvidenceShapeTests
{
    [Test]
    public void E2PlusUnpermittedE4IsTerminalWithoutEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Terminal("r1", InteractionOutcome.Rejected).Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Rejected));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2E3E4IsTheNormalReplayableShape()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2OnlyIsAdmittedOnlyAndEvidenceIncomplete()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
    }

    [Test]
    public void OrphanEffectAndTerminalCutsSurfaceAsAnR1Violation()
    {
        var orphanPermit = new EvidenceFixture().Open().Permit("ghost").Build();
        Assert.That(EvidenceSemantics.CheckStructure(orphanPermit).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("E3 without a preceding E2")), Is.True);
        Assert.That(EvidenceSemantics.ClassifyInteractions(orphanPermit), Is.Empty, "classification is one result per E2; an orphan E3 is not an interaction");

        var orphanTerminal = new EvidenceFixture().Open().Terminal("ghost", InteractionOutcome.Rejected).Build();
        Assert.That(EvidenceSemantics.CheckStructure(orphanTerminal).Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("E4 without a preceding E2")), Is.True);
        Assert.That(EvidenceSemantics.ClassifyInteractions(orphanTerminal), Is.Empty, "an orphan E4 is a violation, not an accepted interaction");

        var mixed = new EvidenceFixture().Open().Admit("r1").Permit("ghost").Terminal("ghost2", InteractionOutcome.Rejected).Build();
        Assert.That(EvidenceSemantics.ClassifyInteractions(mixed).Length, Is.EqualTo(1), "only the real E2 produces a classification");
    }

    [Test]
    public void WaitResolutionBeforeItsPreparationIsRejected()
    {
        var facts = new EvidenceFixture().Open().Resolve("op1", PredicateResolution.Satisfied).Arm("op1").Build();

        var violations = EvidenceSemantics.CheckStructure(facts);
        Assert.That(violations.Any(v => v.Rule == ShapeRule.R1 && v.Description.Contains("precedes its PredicateArmed")), Is.True, "an E6 resolution must come after its E6 preparation in the stream");
        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void E2E3WithoutE4IsOutcomeUnknownAndStopsStrictReplayBeforeTheEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.PermittedWithoutTerminal));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);
    }
}
