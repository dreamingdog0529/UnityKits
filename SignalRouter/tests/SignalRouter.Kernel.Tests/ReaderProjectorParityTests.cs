using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class ReaderProjectorParityTests
{
    private static PredicateAssertion Register(KernelFixture fixture, string id, PredicateExpression expression)
    {
        var contract = new RecordedPredicateRef(new RecordedPredicateId(id), new ContractVersion(1, 0));
        return new PredicateAssertion(contract, new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), expression) })));
    }

    [Test]
    public void TheItemTwoAnswerTableHoldsThroughTheProjector()
    {
        var fixture = new KernelFixture(start: false);
        var labelIsSave = Register(fixture, "labelIsSave", new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("Save")));
        var missingAttribute = Register(fixture, "missingAttribute", new ExistsExpression(new FieldPath("nodes/save/attributes/tooltip")));
        var hiddenNode = Register(fixture, "hiddenNode", new ExistsExpression(new FieldPath("nodes/secret/attributes/label")));
        var unregisteredNode = Register(fixture, "unregisteredNode", new ExistsExpression(new FieldPath("nodes/never-registered/attributes/label")));
        var secretSourceField = Register(fixture, "secretSourceField", new ComparisonExpression(new FieldPath("sources/inventory/secret"), ComparisonOperator.Eq, PredicateOperand.Of("hunter2")));
        var unpublishedSource = Register(fixture, "unpublishedSource", new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Ge, PredicateOperand.Of(1L)));
        fixture.Runtime.Start(fixture.Executor);

        var before = Evaluate(fixture, labelIsSave, missingAttribute, hiddenNode, unregisteredNode, secretSourceField, unpublishedSource);
        Assert.That(before[0], Is.EqualTo(PredicateEvaluationOutcome.Satisfied), "label == 'Save'");
        Assert.That(before[1], Is.EqualTo(PredicateEvaluationOutcome.False), "absent attribute");
        Assert.That(before[2], Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.OutOfScope)), "hidden node");
        Assert.That(before[3], Is.EqualTo(before[2]), "hidden and unregistered nodes answer identically — the exposure equivalence");
        Assert.That(before[4], Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.SourceUnavailable)), "before any publication the whole source is unavailable — even its sensitive field");
        Assert.That(before[5], Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.SourceUnavailable)), "a registered source without a document");

        fixture.PublishInventory(2);
        fixture.AdvanceUntilIdle();
        var after = Evaluate(fixture, unpublishedSource, secretSourceField);
        Assert.That(after[0], Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(after[1], Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Redacted)), "once a document exists the sensitive field answers Redacted, never False");
    }

    private static PredicateEvaluationOutcome[] Evaluate(KernelFixture fixture, params PredicateAssertion[] predicates)
    {
        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(predicates), KernelFixture._agent, observer));
        fixture.AdvanceUntilIdle();
        return observer.Results!.Value.Select(result => result.Outcome).ToArray();
    }
}
