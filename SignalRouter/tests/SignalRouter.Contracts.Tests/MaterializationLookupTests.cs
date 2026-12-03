using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class MaterializationLookupTests
{
    private static readonly string[] _source = new[] { "secretField" };
    private static readonly ViewContractRef _view = new(new ViewContractId("agent-standard"), new ContractVersion(1, 0));

    private static MaterializationLookup Build(CoverageMap? coverage = null, CoverageReason? sourceOmission = null)
    {
        var basis = new ObservationBasis(new RuntimeIncarnationId("incarnation-1"), new SourceRevision(3), _view, new SecurityDomainId("agent-domain"), "root");
        var node = new MaterializedNode(new AuthorKey("save"), NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new MaterializedAttribute("label", FieldValue.Of("Save"), redacted: false), new MaterializedAttribute("nullable", FieldValue.Null, redacted: false), new MaterializedAttribute("secret", default, redacted: true) }), ImmutableArray<MaterializedCapability>.Empty, visibleChildCount: 2);
        var source = new MaterializedSource(new StateSourceKey("inventory"), new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), sourceOmission.HasValue ? ImmutableArray<NamedField>.Empty : ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(5L)) }), ImmutableArray.CreateRange(_source), sourceOmission);
        return new MaterializationLookup(new ObservationMaterialization(basis, ImmutableArray.CreateRange(new[] { node }), ImmutableArray.CreateRange(new[] { source }), coverage ?? CoverageMap.Full));
    }

    [Test]
    public void TheFourComparatorInputsStayDistinct()
    {
        var lookup = Build();

        Assert.That(lookup.Lookup(new FieldPath("nodes/save/attributes/label")), Is.EqualTo(FieldLookup.Present(FieldValue.Of("Save"))));
        Assert.That(lookup.Lookup(new FieldPath("nodes/save/attributes/nullable")), Is.EqualTo(FieldLookup.Present(FieldValue.Null)));
        Assert.That(lookup.Lookup(new FieldPath("nodes/save/attributes/missing")), Is.EqualTo(FieldLookup.Absent));
        Assert.That(lookup.Lookup(new FieldPath("nodes/save/attributes/secret")), Is.EqualTo(FieldLookup.Redacted));
    }

    [Test]
    public void UnmaterializedNodesAnswerOutOfScopeWithoutACoverageEntry()
    {
        var lookup = Build();
        Assert.That(lookup.Lookup(new FieldPath("nodes/hidden/attributes/label")), Is.EqualTo(FieldLookup.OutOfScope), "unregistered, hidden, and out-of-scope nodes answer identically");
        Assert.That(lookup.CountCollection(new FieldPath("nodes/hidden/children")), Is.EqualTo(CollectionCountLookup.OutOfScope));
    }

    [Test]
    public void ATruncatedRegionAnswersItsReasonNeverAFabricatedAbsence()
    {
        var truncated = Build(CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/cut"), CoverageReason.BudgetTruncated) }, maxEntries: 8));

        Assert.That(truncated.Lookup(new FieldPath("nodes/cut/attributes/label")), Is.EqualTo(FieldLookup.Incomplete(CoverageReason.BudgetTruncated)));
        Assert.That(truncated.CountCollection(new FieldPath("nodes/cut/children")), Is.EqualTo(CollectionCountLookup.Incomplete(CoverageReason.BudgetTruncated)));
        Assert.That(truncated.Lookup(new FieldPath("nodes/other/attributes/label")), Is.EqualTo(FieldLookup.OutOfScope), "regions without an entry keep their default answer");
    }

    [Test]
    public void SourceAnswersFollowTheSchemaAndOmission()
    {
        var lookup = Build();
        Assert.That(lookup.Lookup(new FieldPath("sources/inventory/count")), Is.EqualTo(FieldLookup.Present(FieldValue.Of(5L))));
        Assert.That(lookup.Lookup(new FieldPath("sources/inventory/secretField")), Is.EqualTo(FieldLookup.Redacted), "a declared sensitive field answers Redacted even when unpublished");
        Assert.That(lookup.Lookup(new FieldPath("sources/inventory/undeclared")), Is.EqualTo(FieldLookup.Absent));
        Assert.That(lookup.Lookup(new FieldPath("sources/unknown/count")), Is.EqualTo(FieldLookup.OutOfScope));

        var stale = Build(sourceOmission: CoverageReason.Stale);
        Assert.That(stale.Lookup(new FieldPath("sources/inventory/count")), Is.EqualTo(FieldLookup.Incomplete(CoverageReason.Stale)));
    }

    [Test]
    public void ChildCountsAnswerFromTheMaterializedNode()
    {
        var lookup = Build();
        Assert.That(lookup.CountCollection(new FieldPath("nodes/save/children")), Is.EqualTo(CollectionCountLookup.Present(2)));
    }

    [Test]
    public void TheMirrorToUnevaluableStaysSingleSourced()
    {
        Assert.That(FieldLookup.Incomplete(CoverageReason.BudgetTruncated).ToUnevaluable(), Is.EqualTo(CoverageReasons.ToUnevaluable(CoverageReason.BudgetTruncated)));
        Assert.That(FieldLookup.Incomplete(CoverageReason.Virtualized).ToUnevaluable(), Is.EqualTo(OutcomeReason.Incoverage));
        Assert.That(FieldLookup.Incomplete(CoverageReason.Stale).ToUnevaluable(), Is.EqualTo(OutcomeReason.Stale));
    }
}
