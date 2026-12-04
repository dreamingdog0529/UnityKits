using System;
using System.Collections.Immutable;
using System.Text;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class RecordedArgumentsTests
{
    private static readonly byte[] _key = Encoding.UTF8.GetBytes("incarnation-key-a");

    private static readonly ArgumentSchema _schema = new(ImmutableArray.CreateRange(new[] { new ArgumentField("value", FieldType.String, required: true, Sensitivity.Standard), new ArgumentField("token", FieldType.String, required: false, Sensitivity.Sensitive), new ArgumentField("times", FieldType.Integer, required: false, Sensitivity.Standard) }));

    private static InvocationPayload Payload(params NamedField[] fields) => new(ImmutableArray.CreateRange(fields));

    private static RecordedArguments Project(InvocationPayload payload) => InvocationCanonicalizer.Project(TestData.Capability, payload, _schema, _key);

    [Test]
    public void TheProjectionRedigestsToTheCanonicalArgumentDigest()
    {
        var payload = Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("token", FieldValue.Of("hunter2")), new NamedField("times", FieldValue.Of(3L)));
        var canonical = InvocationCanonicalizer.Canonicalize(TestData.Capability, TestData.KeyedTarget("save"), payload, _schema, _key);

        var recorded = Project(payload);

        Assert.That(InvocationCanonicalizer.DigestOf(recorded), Is.EqualTo(canonical.ArgumentDigest), "the recorded form is identity-equivalent to the live payload");
    }

    [Test]
    public void SensitiveValuesBecomeContractScopedReferencesNeverValues()
    {
        var recorded = Project(Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("token", FieldValue.Of("hunter2"))));

        var token = recorded.Fields[0];
        Assert.That(token.Name, Is.EqualTo("token"), "'token' sorts before 'value'");
        Assert.That(token.IsSecret, Is.True);
        Assert.That(token.Secret.Value, Is.EqualTo("6:Invoke@1.0/5:token"), "the reference id is contract-scoped with length-framed components (injective)");
        Assert.That(token.SecretValueDigest.ToHex(), Does.Not.Contain("hunter2"));
        Assert.That(token.ToString(), Does.Not.Contain("hunter2"));
        AssertEx.Throws<InvalidOperationException>(() => _ = token.Value);
    }

    [Test]
    public void ANullSensitiveValueStaysATypedNullNotAReference()
    {
        var payload = Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("token", FieldValue.Null));
        var recorded = Project(payload);

        var token = recorded.Fields[0];
        Assert.That(token.Name, Is.EqualTo("token"));
        Assert.That(token.IsSecret, Is.False);
        Assert.That(token.Value.Kind, Is.EqualTo(FieldValueKind.Null));
        Assert.That(InvocationCanonicalizer.DigestOf(recorded), Is.EqualTo(InvocationCanonicalizer.Canonicalize(TestData.Capability, TestData.KeyedTarget("save"), payload, _schema, _key).ArgumentDigest));
    }

    [Test]
    public void TheProjectionIsPayloadOrderIndependent()
    {
        var first = Project(Payload(new NamedField("value", FieldValue.Of("x")), new NamedField("times", FieldValue.Of(2L))));
        var second = Project(Payload(new NamedField("times", FieldValue.Of(2L)), new NamedField("value", FieldValue.Of("x"))));

        Assert.That(second, Is.EqualTo(first));
        Assert.That(first.Fields[0].Name, Is.EqualTo("times"), "canonical order is ordinal");
    }

    [Test]
    public void TheProjectionValidatesLikeCanonicalization()
    {
        AssertEx.Throws<ArgumentException>(() => Project(Payload(new NamedField("undeclared", FieldValue.Of("x")))));
        AssertEx.Throws<ArgumentException>(() => Project(Payload(new NamedField("times", FieldValue.Of(1L)))));
        AssertEx.Throws<ArgumentException>(() => InvocationCanonicalizer.Project(TestData.Capability, Payload(new NamedField("value", FieldValue.Of("x"))), _schema, Array.Empty<byte>()));
    }

    [Test]
    public void RecordedArgumentsRejectDisorderDuplicatesAndDefaults()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new RecordedArguments(ImmutableArray.CreateRange(new[] { RecordedArgument.OfValue("b", FieldValue.Of("1")), RecordedArgument.OfValue("a", FieldValue.Of("2")) })));
        AssertEx.Throws<ArgumentException>(() => _ = new RecordedArguments(ImmutableArray.CreateRange(new[] { RecordedArgument.OfValue("a", FieldValue.Of("1")), RecordedArgument.OfValue("a", FieldValue.Of("2")) })));
        AssertEx.Throws<ArgumentException>(() => _ = new RecordedArguments(ImmutableArray.CreateRange(new RecordedArgument[] { default })));
        Assert.That(RecordedArguments.Empty.Fields.Length, Is.Zero);
    }

    [Test]
    public void TheUnionLegsAreExclusive()
    {
        var value = RecordedArgument.OfValue("a", FieldValue.Of("1"));
        AssertEx.Throws<InvalidOperationException>(() => _ = value.Secret);
        AssertEx.Throws<InvalidOperationException>(() => _ = value.SecretValueDigest);

        var secret = RecordedArgument.OfSecret("t", new SecretReference("cap@1.0/t"), Digest.FromHex("ab12"));
        AssertEx.Throws<InvalidOperationException>(() => _ = secret.Value);
        AssertEx.Throws<ArgumentException>(() => RecordedArgument.OfSecret("t", default, Digest.FromHex("ab12")));
        AssertEx.Throws<ArgumentException>(() => RecordedArgument.OfSecret("t", new SecretReference("cap@1.0/t"), default));
        AssertEx.Throws<ArgumentException>(() => RecordedArgument.OfValue("t", default));
    }

    [Test]
    public void TheAdmissionCheckpointCarriesTheRecordedForm()
    {
        var checkpoint = EvidenceCheckpoint.Admitted(1, TestData.Operation("r-1"), 1, TestData.SemanticDigest("r-1"), TestData.Invocation("r-1"), TestData.Recorded("r-1"), TestData.KeyedTarget("key-r-1"), TestData.Context(null));

        Assert.That(checkpoint.Arguments, Is.EqualTo(TestData.Recorded("r-1")));

        Action nullArguments = () => _ = EvidenceCheckpoint.Admitted(1, TestData.Operation("r-1"), 1, TestData.SemanticDigest("r-1"), TestData.Invocation("r-1"), null!, TestData.KeyedTarget("key-r-1"), TestData.Context(null));
        AssertEx.Throws<ArgumentNullException>(nullArguments);
    }

    [Test]
    public void ThePredicateArmedCheckpointCarriesTheObservationScope()
    {
        var checkpoint = EvidenceCheckpoint.PredicateArmed(1, TestData.Operation("w-1"), TestData.Predicate, TestData.ArgumentsDigest("w-1"), TestData.SemanticDigest("w-1"), TestData.RecordViewId, TestData.RecordViewVersion, "root", Causality.Root(), 1);

        Assert.That(checkpoint.ObservationScope, Is.EqualTo("root"));

        Action emptyScope = () => _ = EvidenceCheckpoint.PredicateArmed(1, TestData.Operation("w-1"), TestData.Predicate, TestData.ArgumentsDigest("w-1"), TestData.SemanticDigest("w-1"), TestData.RecordViewId, TestData.RecordViewVersion, string.Empty, Causality.Root(), 1);
        AssertEx.Throws<ArgumentException>(emptyScope);
    }
}
