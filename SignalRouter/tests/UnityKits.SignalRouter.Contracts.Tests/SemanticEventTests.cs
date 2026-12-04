using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class SemanticEventTests
{
    [Test]
    public void CausationIsAUnionNotAnIdentifier()
    {
        var byOperation = EventCausation.OfOperation(TestData.Operation("op1"));
        Assert.That(byOperation.Kind, Is.EqualTo(EventCausationKind.Operation));
        Assert.That(byOperation.Operation, Is.EqualTo(TestData.Operation("op1")));
        AssertEx.Throws<InvalidOperationException>(() => _ = byOperation.ExternalHint);

        var external = EventCausation.OfExternal("scene-loader");
        Assert.That(external.ExternalHint, Is.EqualTo("scene-loader"));
        AssertEx.Throws<InvalidOperationException>(() => _ = external.Operation);

        Assert.That(EventCausation.None.Kind, Is.EqualTo(EventCausationKind.None));
        AssertEx.Throws<ArgumentException>(() => EventCausation.OfOperation(default));
    }

    [Test]
    public void ReservedEventKindsMatchTheSpecList()
    {
        Assert.That(EventKind.Admitted.Value, Is.EqualTo("Admitted"));
        Assert.That(EventKind.StateTransition.Value, Is.EqualTo("StateTransition"));
        Assert.That(EventKind.SideEffectDispatched.Value, Is.EqualTo("SideEffectDispatched"));
        Assert.That(EventKind.SideEffectFenceReached.Value, Is.EqualTo("SideEffectFenceReached"));
        Assert.That(EventKind.TerminalCommitted.Value, Is.EqualTo("TerminalCommitted"));
        Assert.That(EventKind.SourcePublicationAdopted.Value, Is.EqualTo("SourcePublicationAdopted"));
        Assert.That(EventKind.PredicateArmed.Value, Is.EqualTo("PredicateArmed"));
        Assert.That(EventKind.PredicateResolved.Value, Is.EqualTo("PredicateResolved"));
        Assert.That(EventKind.AssertionEvaluated.Value, Is.EqualTo("AssertionEvaluated"));
        Assert.That(EventKind.HumanIntentBlocked.Value, Is.EqualTo("HumanIntentBlocked"));
        Assert.That(EventKind.ContaminationObserved.Value, Is.EqualTo("ContaminationObserved"));
        Assert.That(EventKind.InstanceLifecycle.Value, Is.EqualTo("InstanceLifecycle"));
        Assert.That(EventKind.TraceGap.Value, Is.EqualTo("TraceGap"));
        Assert.That(new EventKind("AdapterDefinedKind").IsDefault, Is.False, "the vocabulary is open");
    }

    [Test]
    public void IdentifierParticipationIsPerKindNeverUniversal()
    {
        var mutationEvent = new SemanticEvent(EventKind.Admitted, TestData.InstanceId, EventCausation.OfOperation(TestData.Operation("op1")), operation: TestData.Operation("op1"), logicalOrder: 1);
        Assert.That(mutationEvent.Operation, Is.EqualTo(TestData.Operation("op1")));
        Assert.That(mutationEvent.Revision, Is.Null);

        var lifecycleEvent = new SemanticEvent(EventKind.InstanceLifecycle, TestData.InstanceId, EventCausation.None, revision: 5);
        Assert.That(lifecycleEvent.Operation, Is.Null);
        Assert.That(lifecycleEvent.LogicalOrder, Is.Null);
        Assert.That(lifecycleEvent.Revision, Is.EqualTo(5));
    }

    [Test]
    public void EventsRejectDefaultComponentsAndFreeTextDetails()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticEvent(default, TestData.InstanceId, EventCausation.None));
        AssertEx.Throws<ArgumentNullException>(() => _ = new SemanticEvent(EventKind.Admitted, null!, EventCausation.None));
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticEvent(EventKind.Admitted, "", EventCausation.None));
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticEvent(EventKind.Admitted, TestData.InstanceId, EventCausation.None, operation: default(OperationId)));
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticEvent(EventKind.Admitted, TestData.InstanceId, EventCausation.None, detailCode: "free text with spaces"));
    }
}
