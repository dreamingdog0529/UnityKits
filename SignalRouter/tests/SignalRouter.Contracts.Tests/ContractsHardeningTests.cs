using System;
using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class ContractsHardeningTests
{
    private static readonly string[] _source3 = new[] { "" };
    private static readonly string[] _source2 = new[] { "secret" };
    private static readonly string[] _source = new[] { "count" };
    private const string LoneHighSurrogate = "\uD800";
    private const string LoneLowSurrogate = "\uDC00";

    [Test]
    public void IdentifiersRejectUnpairedSurrogates()
    {
        AssertEx.Throws<ArgumentException>(() =>
            ContractGrammar.ValidateIdentifier("x" + LoneHighSurrogate, "value")
        );
        AssertEx.Throws<ArgumentException>(() =>
            ContractGrammar.ValidateIdentifier(LoneLowSurrogate + "x", "value")
        );
        Assert.That(
            ContractGrammar.ValidateIdentifier("emoji-\U0001F600-ok", "value"),
            Is.EqualTo("emoji-\U0001F600-ok"),
            "a well-formed surrogate pair stays legal"
        );
    }

    [Test]
    public void StringFieldValuesRejectUnpairedSurrogates()
    {
        AssertEx.Throws<ArgumentException>(() => FieldValue.Of("x" + LoneHighSurrogate));
        AssertEx.Throws<ArgumentException>(() => FieldValue.Of(LoneLowSurrogate));
        Assert.That(FieldValue.Of("pair-\U0001F600").AsString, Is.EqualTo("pair-\U0001F600"));
        Assert.That(
            FieldValue.Of("control--ok").AsString,
            Is.EqualTo("control--ok"),
            "free-form values keep permitting control characters — only scalar validity is enforced"
        );
    }

    [Test]
    public void ADefaultNamedFieldIsDetectableAndRejectedBySources()
    {
        Assert.That(default(NamedField).IsDefault, Is.True);
        var contract = new StateSourceContractRef(
            new StateSourceContractId("inventory"),
            new ContractVersion(1, 0)
        );
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(
                new StateSourceKey("inventory"),
                contract,
                ValueArray<NamedField>.From(new[] { default(NamedField) }),
                ValueArray<string>.Empty,
                omission: null
            );
        });
    }

    [Test]
    public void APresentFieldCanNeverAlsoBeRedacted()
    {
        var contract = new StateSourceContractRef(
            new StateSourceContractId("inventory"),
            new ContractVersion(1, 0)
        );
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(
                new StateSourceKey("inventory"),
                contract,
                ValueArray<NamedField>.From(new[] { new NamedField("count", FieldValue.Of(1L)) }),
                ValueArray<string>.From(_source),
                omission: null
            );
        });

        // 省かれたソースでも、伏せ字化された名前は宣言できます。センシティブなスキーマを持つ
        // 利用できないソースについて、プロジェクターが意図している状態です。
        var omitted = new MaterializedSource(
            new StateSourceKey("inventory"),
            contract,
            ValueArray<NamedField>.Empty,
            ValueArray<string>.From(_source2),
            CompletenessReason.SourceUnavailable
        );
        Assert.That(omitted.RedactedFieldNames.Count, Is.EqualTo(1));
    }

    [Test]
    public void RedactedFieldNamesFollowTheIdentifierGrammar()
    {
        var contract = new StateSourceContractRef(
            new StateSourceContractId("inventory"),
            new ContractVersion(1, 0)
        );
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(
                new StateSourceKey("inventory"),
                contract,
                ValueArray<NamedField>.Empty,
                ValueArray<string>.From(_source3),
                omission: null
            );
        });
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(
                new StateSourceKey("inventory"),
                contract,
                ValueArray<NamedField>.Empty,
                ValueArray<string>.From(new[] { "bad" + LoneHighSurrogate }),
                omission: null
            );
        });
    }

    [Test]
    public void CompletenessEntriesRejectUndefinedReasons()
    {
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new CompletenessEntry(new FieldPath("nodes/save"), (CompletenessReason)999);
        });
        Assert.That(
            new CompletenessEntry(
                new FieldPath("nodes/save"),
                CompletenessReason.UnsupportedContract
            ).Reason,
            Is.EqualTo(CompletenessReason.UnsupportedContract),
            "every defined reason stays constructible"
        );
    }
}
