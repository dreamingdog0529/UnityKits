using System;
using System.Text;
using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class InvocationCanonicalizerTests
{
    private static readonly byte[] _keyA = Encoding.UTF8.GetBytes("incarnation-key-a");
    private static readonly byte[] _keyB = Encoding.UTF8.GetBytes("incarnation-key-b");

    private static readonly ArgumentSchema _schema = new(
        ValueArray<ArgumentField>.From(
            new[]
            {
                new ArgumentField("value", FieldType.String, required: true, Sensitivity.Standard),
                new ArgumentField(
                    "token",
                    FieldType.String,
                    required: false,
                    Sensitivity.Sensitive
                ),
                new ArgumentField(
                    "times",
                    FieldType.Integer,
                    required: false,
                    Sensitivity.Standard
                ),
            }
        )
    );

    private static InvocationPayload Payload(params NamedField[] fields) =>
        new(ValueArray<NamedField>.From(fields));

    private static CanonicalInvocation Canonicalize(
        InvocationPayload payload,
        byte[]? key = null
    ) =>
        InvocationCanonicalizer.Canonicalize(
            TestData.Capability,
            TestData.KeyedTarget("save"),
            payload,
            _schema,
            key ?? _keyA
        );

    [Test]
    public void DerivationIsDeterministicAndOrderIndependent()
    {
        var first = Canonicalize(
            Payload(
                new NamedField("value", FieldValue.Of("x")),
                new NamedField("times", FieldValue.Of(2L))
            )
        );
        var second = Canonicalize(
            Payload(
                new NamedField("times", FieldValue.Of(2L)),
                new NamedField("value", FieldValue.Of("x"))
            )
        );

        Assert.That(second.Fingerprint, Is.EqualTo(first.Fingerprint));
        Assert.That(second.Arguments, Is.EqualTo(first.Arguments));
    }

    [Test]
    public void PayloadDifferencesChangeTheFingerprint()
    {
        var baseline = Canonicalize(Payload(new NamedField("value", FieldValue.Of("x"))));
        var differentValue = Canonicalize(Payload(new NamedField("value", FieldValue.Of("y"))));
        var extraField = Canonicalize(
            Payload(
                new NamedField("value", FieldValue.Of("x")),
                new NamedField("times", FieldValue.Of(1L))
            )
        );

        Assert.That(differentValue.Fingerprint, Is.Not.EqualTo(baseline.Fingerprint));
        Assert.That(extraField.Fingerprint, Is.Not.EqualTo(baseline.Fingerprint));
    }

    [Test]
    public void TargetAndContractParticipateInTheFingerprint()
    {
        var payload = Payload(new NamedField("value", FieldValue.Of("x")));
        var baseline = Canonicalize(payload);
        var otherTarget = InvocationCanonicalizer.Canonicalize(
            TestData.Capability,
            TestData.KeyedTarget("other"),
            payload,
            _schema,
            _keyA
        );

        Assert.That(otherTarget.Fingerprint, Is.Not.EqualTo(baseline.Fingerprint));
        Assert.That(
            otherTarget.Arguments,
            Is.EqualTo(baseline.Arguments),
            "the argument digest covers arguments only"
        );
    }

    [Test]
    public void SensitiveValuesRequireTheKeyAndNeverAppearBare()
    {
        // security-resources.md §4 のとおりです。エントロピーの低いシークレットは、当て推量のハッシュで
        // 確かめられてはいけません。センシティブな寄与は鍵つきなので、実行時の鍵がなければ、
        // 同じペイロードでも違う鍵のもとでは違うダイジェストになります。
        var payload = Payload(
            new NamedField("value", FieldValue.Of("x")),
            new NamedField("token", FieldValue.Of("hunter2"))
        );

        var underKeyA = Canonicalize(payload, _keyA);
        var underKeyB = Canonicalize(payload, _keyB);
        Assert.That(underKeyB.Arguments, Is.Not.EqualTo(underKeyA.Arguments));
        Assert.That(Canonicalize(payload, _keyA).Arguments, Is.EqualTo(underKeyA.Arguments));

        AssertEx.Throws<ArgumentException>(() =>
            InvocationCanonicalizer.Canonicalize(
                TestData.Capability,
                TestData.KeyedTarget("save"),
                payload,
                _schema,
                Array.Empty<byte>()
            )
        );
    }

    [Test]
    public void SchemaViolationsAreRejected()
    {
        AssertEx.Throws<ArgumentException>(() =>
            Canonicalize(Payload(new NamedField("unknown", FieldValue.Of("x"))))
        );
        AssertEx.Throws<ArgumentException>(() =>
            Canonicalize(Payload(new NamedField("value", FieldValue.Of(1L))))
        );
        AssertEx.Throws<ArgumentException>(() => Canonicalize(InvocationPayload.Empty));
    }

    [Test]
    public void SeparatorCharactersInValuesCannotForgeCollisions()
    {
        // 長さでフレームすることで、値の中に、素朴なエンコーディングが頼るような記録や項目の
        // 区切りが埋め込まれていても、正規の形は単射のままでいられます。
        var forged = Canonicalize(
            Payload(new NamedField("value", FieldValue.Of("x\u001etimes\u001fi\u001f2")))
        );
        var genuine = Canonicalize(
            Payload(
                new NamedField("value", FieldValue.Of("x")),
                new NamedField("times", FieldValue.Of(2L))
            )
        );

        Assert.That(forged.Fingerprint, Is.Not.EqualTo(genuine.Fingerprint));
        Assert.That(forged.Arguments, Is.Not.EqualTo(genuine.Arguments));
    }

    [Test]
    public void PayloadFieldNamesAreUnique()
    {
        AssertEx.Throws<ArgumentException>(() =>
            _ = Payload(
                new NamedField("value", FieldValue.Of("x")),
                new NamedField("value", FieldValue.Of("y"))
            )
        );
    }
}
