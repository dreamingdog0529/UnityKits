using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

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
