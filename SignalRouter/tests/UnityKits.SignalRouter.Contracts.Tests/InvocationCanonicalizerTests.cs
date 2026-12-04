using System;
using System.Collections.Immutable;
using System.Text;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class InvocationCanonicalizerTests
{
    private static readonly byte[] _keyA = Encoding.UTF8.GetBytes("incarnation-key-a");
    private static readonly byte[] _keyB = Encoding.UTF8.GetBytes("incarnation-key-b");

    private static readonly ArgumentSchema _schema = new(ImmutableArray.CreateRange(new[] { new ArgumentField("value", FieldType.String, required: true, Sensitivity.Standard), new ArgumentField("token", FieldType.String, required: false, Sensitivity.Sensitive), new ArgumentField("times", FieldType.Integer, required: false, Sensitivity.Standard) }));

    private static InvocationPayload Payload(params NamedField[] fields) => new(ImmutableArray.CreateRange(fields));

    private static CanonicalInvocation Canonicalize(InvocationPayload payload, byte[]? key = null) => InvocationCanonicalizer.Canonicalize(TestData.Capability, TestData.KeyedTarget("save"), payload, _schema, key ?? _keyA);

    [Test]
    public void DerivationIsDeterministicAndOrderIndependent()
    {
        var first = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("times", FieldValue.Of(2L))));
        var second = Canonicalize(Payload(new NamedField("times", FieldValue.Of(2L)), new NamedField("value", FieldValue.Of("x"))));

        Assert.That(second.SemanticDigest, Is.EqualTo(first.SemanticDigest));
        Assert.That(second.ArgumentDigest, Is.EqualTo(first.ArgumentDigest));
    }

    [Test]
    public void PayloadDifferencesChangeTheSemanticDigest()
    {
        var baseline = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x"))));
        var differentValue = Canonicalize(Payload(new NamedField("value", FieldValue.Of("y"))));
        var extraField = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("times", FieldValue.Of(1L))));

        Assert.That(differentValue.SemanticDigest, Is.Not.EqualTo(baseline.SemanticDigest));
        Assert.That(extraField.SemanticDigest, Is.Not.EqualTo(baseline.SemanticDigest));
    }

    [Test]
    public void TargetAndContractParticipateInTheSemanticDigest()
    {
        var payload = Payload(new NamedField("value", FieldValue.Of("x")));
        var baseline = Canonicalize(payload);
        var otherTarget = InvocationCanonicalizer.Canonicalize(TestData.Capability, TestData.KeyedTarget("other"), payload, _schema, _keyA);

        Assert.That(otherTarget.SemanticDigest, Is.Not.EqualTo(baseline.SemanticDigest));
        Assert.That(otherTarget.ArgumentDigest, Is.EqualTo(baseline.ArgumentDigest), "the argument digest covers arguments only");
    }

    [Test]
    public void SensitiveValuesRequireTheKeyAndNeverAppearBare()
    {
        var payload = Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("token", FieldValue.Of("hunter2")));

        var underKeyA = Canonicalize(payload, _keyA);
        var underKeyB = Canonicalize(payload, _keyB);
        Assert.That(underKeyB.ArgumentDigest, Is.Not.EqualTo(underKeyA.ArgumentDigest));
        Assert.That(Canonicalize(payload, _keyA).ArgumentDigest, Is.EqualTo(underKeyA.ArgumentDigest));

        AssertEx.Throws<ArgumentException>(() => InvocationCanonicalizer.Canonicalize(TestData.Capability, TestData.KeyedTarget("save"), payload, _schema, Array.Empty<byte>()));
    }

    [Test]
    public void SchemaViolationsAreRejected()
    {
        AssertEx.Throws<ArgumentException>(() => Canonicalize(Payload(new NamedField("unknown", FieldValue.Of("x")))));
        AssertEx.Throws<ArgumentException>(() => Canonicalize(Payload(new NamedField("value", FieldValue.Of(1L)))));
        AssertEx.Throws<ArgumentException>(() => Canonicalize(InvocationPayload.Empty));
    }

    [Test]
    public void SeparatorCharactersInValuesCannotForgeCollisions()
    {
        var forged = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x\u001etimes\u001fi\u001f2"))));
        var genuine = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("times", FieldValue.Of(2L))));

        Assert.That(forged.SemanticDigest, Is.Not.EqualTo(genuine.SemanticDigest));
        Assert.That(forged.ArgumentDigest, Is.Not.EqualTo(genuine.ArgumentDigest));
    }

    [Test]
    public void PayloadFieldNamesAreUnique()
    {
        AssertEx.Throws<ArgumentException>(() => _ = Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("value", FieldValue.Of("y"))));
    }
}
