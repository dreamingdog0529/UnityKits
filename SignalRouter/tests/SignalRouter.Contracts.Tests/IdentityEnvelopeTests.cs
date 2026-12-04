using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class IdentityEnvelopeTests
{
    private static readonly string[] _expected = new[] { "HumanDirected", "Automation", "Unknown" };

    [Test]
    public void ContinuationCausalityCarriesAllThreeBindingComponents()
    {
        var link = new ContinuationLink(TestData.Operation("parent"), 0, TestData.SemanticDigest("child"));
        var causality = Causality.OfContinuation(link);

        Assert.That(causality.Kind, Is.EqualTo(CausalityKind.Continuation));
        Assert.That(causality.Continuation, Is.EqualTo(link));
        Assert.That(causality.Continuation!.Value.ParentOperationId, Is.EqualTo(TestData.Operation("parent")));
        Assert.That(causality.Continuation!.Value.ContinuationOrdinal, Is.EqualTo(0));
        Assert.That(causality.Continuation!.Value.SemanticDigest, Is.EqualTo(TestData.SemanticDigest("child")));
    }

    [Test]
    public void ContinuationLinkRejectsMissingComponents()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new ContinuationLink(default, 0, TestData.SemanticDigest("child")));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = new ContinuationLink(TestData.Operation("parent"), -1, TestData.SemanticDigest("child")));
        AssertEx.Throws<ArgumentException>(() => _ = new ContinuationLink(TestData.Operation("parent"), 0, default));
        AssertEx.Throws<ArgumentException>(() => Causality.OfContinuation(default));
    }

    [Test]
    public void NonContinuationCausalityCarriesNoLink()
    {
        Assert.That(Causality.Root().Continuation, Is.Null);
        Assert.That(Causality.OfExternalTrigger("scene-load").Continuation, Is.Null);
        Assert.That(Causality.OfExternalTrigger(null).ExternalTriggerHint, Is.Null);
    }

    [Test]
    public void InvocationContextCarriesOrthogonalFields()
    {
        var context = new InvocationContext(new Principal(Principal.WellKnownKinds.LocalUser, "user-1"), "physical-input", Provenance.HumanDirected, Causality.Root(), "corr-1");

        Assert.That(context.Principal.Kind, Is.EqualTo("LocalUser"));
        Assert.That(context.Origin, Is.EqualTo("physical-input"));
        Assert.That(context.Provenance, Is.EqualTo(Provenance.HumanDirected));
        Assert.That(context.Causality.Kind, Is.EqualTo(CausalityKind.Root));
        Assert.That(context.CorrelationId, Is.EqualTo("corr-1"));
    }

    [Test]
    public void InvocationContextDefaultsAndValidatesIdentifiers()
    {
        var context = InvocationContext.Default;
        Assert.That(context.Principal, Is.EqualTo(Principal.Default));
        Assert.That(context.Origin, Is.EqualTo(InvocationContext.DefaultOrigin));
        Assert.That(context.Causality, Is.EqualTo(Causality.Root()));
        Assert.That(context.CorrelationId, Is.Null);

        AssertEx.Throws<ArgumentException>(() => _ = new InvocationContext(origin: ""));
        AssertEx.Throws<ArgumentException>(() => _ = new InvocationContext(correlationId: "bad\ncorr"));
    }

    [Test]
    public void ProvenanceIsAClosedThreeValueVocabulary()
    {
        Assert.That(Enum.GetNames<Provenance>(), Is.EqualTo(_expected));
    }
}
