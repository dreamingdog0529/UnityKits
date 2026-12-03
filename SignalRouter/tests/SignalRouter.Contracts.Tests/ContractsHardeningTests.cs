using System;
using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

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
        AssertEx.Throws<ArgumentException>(() => ContractGrammar.ValidateIdentifier("x" + LoneHighSurrogate, "value"));
        AssertEx.Throws<ArgumentException>(() => ContractGrammar.ValidateIdentifier(LoneLowSurrogate + "x", "value"));
        Assert.That(ContractGrammar.ValidateIdentifier("emoji-\U0001F600-ok", "value"), Is.EqualTo("emoji-\U0001F600-ok"), "a well-formed surrogate pair stays legal");
    }

    [Test]
    public void StringFieldValuesRejectUnpairedSurrogates()
    {
        AssertEx.Throws<ArgumentException>(() => FieldValue.Of("x" + LoneHighSurrogate));
        AssertEx.Throws<ArgumentException>(() => FieldValue.Of(LoneLowSurrogate));
        Assert.That(FieldValue.Of("pair-\U0001F600").AsString, Is.EqualTo("pair-\U0001F600"));
        Assert.That(FieldValue.Of("control--ok").AsString, Is.EqualTo("control--ok"), "free-form values keep permitting control characters — only scalar validity is enforced");
    }

    [Test]
    public void ADefaultNamedFieldIsDetectableAndRejectedBySources()
    {
        Assert.That(default(NamedField).IsDefault, Is.True);
        var contract = new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0));
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(new StateSourceKey("inventory"), contract, ImmutableArray.CreateRange(new[] { default(NamedField) }), ImmutableArray<string>.Empty, omission: null);
        });
    }

    [Test]
    public void APresentFieldCanNeverAlsoBeRedacted()
    {
        var contract = new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0));
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(new StateSourceKey("inventory"), contract, ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(1L)) }), ImmutableArray.CreateRange(_source), omission: null);
        });

        var omitted = new MaterializedSource(new StateSourceKey("inventory"), contract, ImmutableArray<NamedField>.Empty, ImmutableArray.CreateRange(_source2), CoverageReason.SourceUnavailable);
        Assert.That(omitted.RedactedFieldNames.Length, Is.EqualTo(1));
    }

    [Test]
    public void RedactedFieldNamesFollowTheIdentifierGrammar()
    {
        var contract = new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0));
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(new StateSourceKey("inventory"), contract, ImmutableArray<NamedField>.Empty, ImmutableArray.CreateRange(_source3), omission: null);
        });
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new MaterializedSource(new StateSourceKey("inventory"), contract, ImmutableArray<NamedField>.Empty, ImmutableArray.CreateRange(new[] { "bad" + LoneHighSurrogate }), omission: null);
        });
    }

    [Test]
    public void CoverageEntriesRejectUndefinedReasons()
    {
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new CoverageEntry(new FieldPath("nodes/save"), (CoverageReason)999);
        });
        Assert.That(new CoverageEntry(new FieldPath("nodes/save"), CoverageReason.UnsupportedContract).Reason, Is.EqualTo(CoverageReason.UnsupportedContract), "every defined reason stays constructible");
    }
}
