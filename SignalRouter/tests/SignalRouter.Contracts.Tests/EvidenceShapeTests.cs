using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class EvidenceShapeTests
{
    [Test]
    public void E2PlusUnpermittedE4IsTerminalWithoutEffect()
    {
        // 1行目です。「E2 + E4 で effectPermitted = false | 拒否、エフェクト前の
        // キャンセル、またはエフェクト前の証拠の失敗。エフェクトはゼロです」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Terminal("r1", InteractionOutcome.Rejected)
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Rejected));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2E3E4IsTheNormalReplayableShape()
    {
        // 2行目です。「E2 + E3 + E4 | エフェクトは許可されていて、ターミナルは分かっています」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(classification.EvidenceIncomplete, Is.False);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.False);
    }

    [Test]
    public void E2OnlyIsAdmittedOnlyAndEvidenceIncomplete()
    {
        // 3行目です。「E2 だけ | エフェクトは許可されませんでした（E3 が許可です）…リーダーは
        // そのインタラクションを、証拠が不完全なものとして扱います」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
    }

    [Test]
    public void E2E3WithoutE4IsOutcomeUnknownAndStopsStrictReplayBeforeTheEffect()
    {
        // 4行目です。「E2 + E3 で、E4 がない | エフェクトが起きたかどうかは分かりません。
        // OutcomeUnknown です。厳密な再生は、このインタラクションのエフェクトを許可する前に止まります」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.PermittedWithoutTerminal));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(classification.EvidenceIncomplete, Is.True);
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);
    }
}
