using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Comparison.Tests;

public sealed class SemanticComparatorTests
{
    private static readonly string[] _expected2 = new[] { "nodes/alpha/attributes/label", "nodes/beta", "sources/inventory/count" };
    private static readonly string[] _source3 = new[] { "attributes/label" };
    private static readonly string[] _expected = new[] { "nodes/save/role:ValueMismatch", "nodes/save/parent:ValueMismatch", "nodes/save/children:CountMismatch" };
    private static readonly string[] _source2 = new[] { "count" };
    private static readonly string[] _source = new[] { "label" };
    private static readonly string[] _redacted = new[] { "secret" };
    private const string RecordViewId = "record-standard";
    private const string RecordDomain = "record-domain";
    private static readonly CapabilityId _invoke = new("Invoke");

    private static ObservationBasis Basis(string scope = "root") => new("incarnation-1", 5, RecordViewId, RecordDomain, scope);

    private static ObservedNode Node(string key, string role = "button", string? parent = null, int children = 0, ObservedAttribute[]? attributes = null, ObservedCapability[]? capabilities = null) =>
        new(key, new NodeRole(role), parent, attributes == null ? ImmutableArray<ObservedAttribute>.Empty : ImmutableArray.CreateRange(attributes), capabilities == null ? ImmutableArray<ObservedCapability>.Empty : ImmutableArray.CreateRange(capabilities), children);

    private static ObservedSource Source(string key, NamedField[]? fields = null, string[]? redacted = null, CoverageReason? omission = null, string contractVersion = ContractGrammar.DefaultVersion) =>
        new(key, "inventory", fields == null ? ImmutableArray<NamedField>.Empty : ImmutableArray.CreateRange(fields), redacted == null ? ImmutableArray<string>.Empty : ImmutableArray.CreateRange(redacted), omission, contractVersion);

    private static ObservationSnapshot State(ObservedNode[]? nodes = null, ObservedSource[]? sources = null, CoverageMap? coverage = null) =>
        new(Basis(), nodes == null ? ImmutableArray<ObservedNode>.Empty : ImmutableArray.CreateRange(nodes), sources == null ? ImmutableArray<ObservedSource>.Empty : ImmutableArray.CreateRange(sources), coverage ?? CoverageMap.Full);

    private static ReplayComparisonProfile Profile(
        ComparedNodeRule[]? nodeRules = null,
        ComparedSourceRule[]? sourceRules = null,
        ItemKeyRule[]? itemKeyRules = null,
        CollectionRule[]? collectionRules = null,
        NormalizationRule[]? normalizationRules = null,
        bool requireCompleteForScope = true,
        ExtensionPolicy[]? extensions = null,
        string nodeMatching = ReplayComparisonProfile.MatchByAuthorKey,
        string? version = null,
        string[]? projectableFrom = null
    ) =>
        new(
            "strict",
            version ?? ContractGrammar.DefaultVersion,
            RecordViewId,
            ContractGrammar.DefaultVersion,
            "root",
            "default-redaction",
            nodeMatching,
            nodeRules == null ? ImmutableArray<ComparedNodeRule>.Empty : ImmutableArray.CreateRange(nodeRules),
            sourceRules == null ? ImmutableArray<ComparedSourceRule>.Empty : ImmutableArray.CreateRange(sourceRules),
            itemKeyRules == null ? ImmutableArray<ItemKeyRule>.Empty : ImmutableArray.CreateRange(itemKeyRules),
            collectionRules == null ? ImmutableArray<CollectionRule>.Empty : ImmutableArray.CreateRange(collectionRules),
            normalizationRules == null ? ImmutableArray<NormalizationRule>.Empty : ImmutableArray.CreateRange(normalizationRules),
            requireCompleteForScope,
            extensions == null ? ImmutableArray<ExtensionPolicy>.Empty : ImmutableArray.CreateRange(extensions),
            projectableFrom == null ? ImmutableArray<string>.Empty : ImmutableArray.CreateRange(projectableFrom)
        );

    private static SemanticComparator Comparator() => new();

    private static ObservationSnapshot Representative() =>
        State(
            nodes: new[]
            {
                Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("Save"), redacted: false), new ObservedAttribute("token", default, redacted: true) }, capabilities: new[] { new ObservedCapability(_invoke, available: true) }, children: 2),
                Node("secret", role: "container", parent: "save"),
            },
            sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(5L)) }, redacted: _redacted) }
        );

    [Test]
    public void IdenticalCompleteInputsCompareEqual()
    {
        var result = Comparator().CompareState(Representative(), Representative(), Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
        Assert.That(result.IsEqual, Is.True);
        Assert.That(result.Diff, Is.Null, "a diff never exists for Equal");
    }

    [Test]
    public void IdenticalInputsCompareEqualUnderNarrowingRulesAndIdentityNormalization()
    {
        var profile = Profile(nodeRules: new[] { new ComparedNodeRule("button", ImmutableArray.CreateRange(_source)) }, sourceRules: new[] { new ComparedSourceRule("inventory", ImmutableArray.CreateRange(_source2)) }, normalizationRules: new[] { new NormalizationRule("nodes/save/attributes/label", NormalizationRule.Identity) }, extensions: new[] { new ExtensionPolicy("futureext", mandatory: false) });
        var result = Comparator().CompareState(Representative(), Representative(), profile);
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
    }

    private static ObservationSnapshot WithLabelState(string state)
    {
        var attributes = state switch
        {
            "value" => new[] { new ObservedAttribute("label", FieldValue.Of("Save"), false) },
            "null" => new[] { new ObservedAttribute("label", FieldValue.Null, false) },
            "redacted" => new[] { new ObservedAttribute("label", default, true) },
            _ => Array.Empty<ObservedAttribute>(),
        };
        return State(nodes: new[] { Node("save", attributes: attributes) });
    }

    [Test]
    public void TheFourFieldStatesAreDistinctPairwise()
    {
        var states = new[] { "value", "null", "absent", "redacted" };
        foreach (var left in states)
        {
            foreach (var right in states)
            {
                var result = Comparator().CompareState(WithLabelState(left), WithLabelState(right), Profile());
                if (left == right)
                {
                    Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), $"{left} vs {right}");
                }
                else
                {
                    Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged), $"{left} vs {right}");
                    Assert.That(result.Diff!.Entries[0].DetailCode, Is.EqualTo("StateMismatch"));
                    Assert.That(result.Diff.Entries[0].Path, Is.EqualTo("nodes/save/attributes/label"));
                }
            }
        }
    }

    [Test]
    public void DifferingValuesDivergeWithRenderedValues()
    {
        var left = WithLabelState("value");
        var right = State(nodes: new[] { Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("Saved"), false) }) });
        var result = Comparator().CompareState(left, right, Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        var entry = result.Diff!.Entries[0];
        Assert.That(entry.DetailCode, Is.EqualTo("ValueMismatch"));
        Assert.That(entry.Recorded, Is.EqualTo("value:Save"));
        Assert.That(entry.Actual, Is.EqualTo("value:Saved"));
    }

    [Test]
    public void MissingAndUnexpectedNodesDiverge()
    {
        var both = State(nodes: new[] { Node("alpha"), Node("omega") });
        var onlyAlpha = State(nodes: new[] { Node("alpha") });

        var missing = Comparator().CompareState(both, onlyAlpha, Profile());
        Assert.That(missing.Diff!.Entries[0].DetailCode, Is.EqualTo("NodeMissing"));
        Assert.That(missing.Diff.Entries[0].Path, Is.EqualTo("nodes/omega"));

        var unexpected = Comparator().CompareState(onlyAlpha, both, Profile());
        Assert.That(unexpected.Diff!.Entries[0].DetailCode, Is.EqualTo("NodeUnexpected"));
    }

    [Test]
    public void RoleParentAndChildCountDiverge()
    {
        var left = State(nodes: new[] { Node("a"), Node("save", parent: "a", children: 1) });
        var right = State(nodes: new[] { Node("a"), Node("save", role: "textbox", parent: null, children: 3) });
        var result = Comparator().CompareState(left, right, Profile());
        var codes = new List<string>();
        foreach (var entry in result.Diff!.Entries)
        {
            codes.Add(entry.Path + ":" + entry.DetailCode);
        }

        Assert.That(codes, Is.EqualTo(_expected));
    }

    [Test]
    public void CapabilityAvailabilityDiverges()
    {
        var left = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(_invoke, available: true) }) });
        var right = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(_invoke, available: false) }) });
        var result = Comparator().CompareState(left, right, Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(result.Diff!.Entries.Length, Is.EqualTo(1));
        Assert.That(result.Diff.Entries[0].DetailCode, Is.EqualTo("AvailabilityMismatch"));
        Assert.That(result.Diff.Entries[0].Path, Is.EqualTo("nodes/save/capabilities/Invoke/available"));
    }

    [Test]
    public void ANodeRuleNarrowsTheComparedAttributeSet()
    {
        var left = State(nodes: new[] { Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("Save"), false), new ObservedAttribute("tooltip", FieldValue.Of("old"), false) }) });
        var right = State(nodes: new[] { Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("Save"), false), new ObservedAttribute("tooltip", FieldValue.Of("new"), false) }) });
        var narrowed = Profile(nodeRules: new[] { new ComparedNodeRule("button", ImmutableArray.CreateRange(_source)) });

        Assert.That(Comparator().CompareState(left, right, narrowed).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), "the rule excludes the differing tooltip");
        Assert.That(Comparator().CompareState(left, right, Profile()).Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged), "default-strict compares every field");
    }

    [Test]
    public void SourceRulesSelectTheStrictScopeSourceSet()
    {
        var left = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }), Source("noise", fields: new[] { new NamedField("count", FieldValue.Of(10L)) }) });
        var right = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }), Source("noise", fields: new[] { new NamedField("count", FieldValue.Of(20L)) }) });
        var scoped = Profile(sourceRules: new[] { new ComparedSourceRule("inventory", ImmutableArray.CreateRange(_source2)) });

        Assert.That(Comparator().CompareState(left, right, scoped).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), "unlisted sources are outside strict scope");
        Assert.That(Comparator().CompareState(left, right, Profile()).Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged), "default-strict compares every source");
    }

    [Test]
    public void DeterministicSourceAbsenceComparesAsAState()
    {
        var unavailable = State(sources: new[] { Source("inventory", omission: CoverageReason.SourceUnavailable) });
        var present = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }) });

        Assert.That(Comparator().CompareState(unavailable, unavailable, Profile()).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
        var mixed = Comparator().CompareState(unavailable, present, Profile());
        Assert.That(mixed.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(mixed.Diff!.Entries[0].DetailCode, Is.EqualTo("StateMismatch"));
        Assert.That(mixed.Diff.Entries[0].Recorded, Is.EqualTo("unavailable"));
    }

    [Test]
    public void OutOfTierOmissionsAreIncomparable()
    {
        var stale = State(sources: new[] { Source("inventory", omission: CoverageReason.Stale) });
        var fresh = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }) });
        var result = Comparator().CompareState(stale, fresh, Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(OutcomeReason.Stale));

        var unsupported = State(sources: new[] { Source("inventory", omission: CoverageReason.UnsupportedContract) });
        var unsupportedResult = Comparator().CompareState(unsupported, fresh, Profile());
        Assert.That(unsupportedResult.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(unsupportedResult.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedContract));
    }

    [Test]
    public void ASourceContractMismatchDiverges()
    {
        var left = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }) });
        var right = State(sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }, contractVersion: "2.0") });
        var result = Comparator().CompareState(left, right, Profile());
        Assert.That(result.Diff!.Entries[0].DetailCode, Is.EqualTo("ContractMismatch"));
        Assert.That(result.Diff.Entries[0].Recorded, Is.EqualTo("inventory@1.0"));
        Assert.That(result.Diff.Entries[0].Actual, Is.EqualTo("inventory@2.0"));
    }

    private sealed class UppercaseNormalizer : IValueNormalizer
    {
        public string Code => "Uppercase";

        public FieldValue Normalize(FieldValue value) => value.Kind == FieldValueKind.String ? FieldValue.Of(value.AsString.ToUpperInvariant()) : value;
    }

    [Test]
    public void ARegisteredNormalizerAppliesBeforeEquality()
    {
        var comparator = new SemanticComparator(new IValueNormalizer[] { new UppercaseNormalizer() });
        var left = WithLabelState("value");
        var right = State(nodes: new[] { Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("SAVE"), false) }) });
        var normalized = Profile(normalizationRules: new[] { new NormalizationRule("nodes/save/attributes/label", "Uppercase") });

        Assert.That(comparator.CompareState(left, right, normalized).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
        Assert.That(comparator.CompareState(left, right, Profile()).Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged), "without the rule the raw values differ");
    }

    [Test]
    public void AnUnknownNormalizerCodeRefusesTheComparison()
    {
        var profile = Profile(normalizationRules: new[] { new NormalizationRule("nodes/save/attributes/label", "Nope") });
        var result = Comparator().CompareState(WithLabelState("value"), WithLabelState("value"), profile);
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(new OutcomeReason("UnknownNormalizer")));
    }

    [Test]
    public void RequiredCoverageRefusesIncompleteInput()
    {
        var incomplete = State(coverage: CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/save"), CoverageReason.BudgetTruncated) }, maxEntries: 8));
        var result = Comparator().CompareState(incomplete, State(), Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(OutcomeReason.Incomplete));
    }

    [Test]
    public void CoincidingUnknownRegionsCompareWithoutTheRequirement()
    {
        CoverageMap Truncated() => CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/save"), CoverageReason.BudgetTruncated) }, maxEntries: 8);
        var relaxed = Profile(requireCompleteForScope: false);

        Assert.That(Comparator().CompareState(State(coverage: Truncated()), State(coverage: Truncated()), relaxed).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), "unknown is the fourth input at region granularity — coinciding regions compare");
        var asymmetric = Comparator().CompareState(State(coverage: Truncated()), State(), relaxed);
        Assert.That(asymmetric.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(asymmetric.IncomparableReason, Is.EqualTo(OutcomeReason.Incomplete), "differing unknown regions cannot be told apart from divergence");
    }

    [Test]
    public void AMandatoryUnknownExtensionIsIncomparable()
    {
        var profile = Profile(extensions: new[] { new ExtensionPolicy("futureext", mandatory: true) });
        var result = Comparator().CompareState(State(), State(), profile);
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(OutcomeReason.UnknownMandatoryExtension));
    }

    [Test]
    public void UnsupportedMatchingAndRulesAreRefused()
    {
        var matchingResult = Comparator().CompareState(State(), State(), Profile(nodeMatching: "Locator"));
        Assert.That(matchingResult.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(matchingResult.IncomparableReason, Is.EqualTo(new OutcomeReason("UnsupportedNodeMatching")));

        var itemKeyResult = Comparator().CompareState(State(), State(), Profile(itemKeyRules: new[] { new ItemKeyRule("nodes/list/children", "id") }));
        Assert.That(itemKeyResult.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(itemKeyResult.IncomparableReason, Is.EqualTo(new OutcomeReason("UnsupportedProfileRule")));

        var collectionResult = Comparator().CompareState(State(), State(), Profile(collectionRules: new[] { new CollectionRule("nodes/list/children", CollectionComparison.Ordered) }));
        Assert.That(collectionResult.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(collectionResult.IncomparableReason, Is.EqualTo(new OutcomeReason("UnsupportedProfileRule")));

        var multiSegmentResult = Comparator().CompareState(State(), State(), Profile(nodeRules: new[] { new ComparedNodeRule("button", ImmutableArray.CreateRange(_source3)) }));
        Assert.That(multiSegmentResult.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(multiSegmentResult.IncomparableReason, Is.EqualTo(new OutcomeReason("UnsupportedProfileRule")));
    }

    [Test]
    public void AListedSourceAbsentOnBothSidesIsEqualAbsence()
    {
        var scoped = Profile(sourceRules: new[] { new ComparedSourceRule("inventory", ImmutableArray.CreateRange(_source2)) });
        Assert.That(Comparator().CompareState(State(), State(), scoped).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
    }

    [Test]
    public void MissingAndUnexpectedCapabilitiesDiverge()
    {
        var setText = new CapabilityId("SetText");
        var left = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(_invoke, true), new ObservedCapability(setText, true) }) });
        var right = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(setText, true) }) });

        var missing = Comparator().CompareState(left, right, Profile());
        Assert.That(missing.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(missing.Diff!.Entries.Length, Is.EqualTo(1));
        Assert.That(missing.Diff.Entries[0].DetailCode, Is.EqualTo("CapabilityMissing"));
        Assert.That(missing.Diff.Entries[0].Path, Is.EqualTo("nodes/save/capabilities/Invoke"));

        var unexpected = Comparator().CompareState(right, left, Profile());
        Assert.That(unexpected.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(unexpected.Diff!.Entries.Length, Is.EqualTo(1));
        Assert.That(unexpected.Diff.Entries[0].DetailCode, Is.EqualTo("CapabilityUnexpected"));
        Assert.That(unexpected.Diff.Entries[0].Path, Is.EqualTo("nodes/save/capabilities/Invoke"));
    }

    [Test]
    public void ResidualContentInsideCoincidingUnknownRegionsIsMasked()
    {
        CoverageMap Truncated() => CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/save"), CoverageReason.BudgetTruncated) }, maxEntries: 8);
        var relaxed = Profile(requireCompleteForScope: false);

        var left = State(nodes: new[] { Node("other"), Node("save", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("partial-a"), false) }) }, coverage: Truncated());
        var right = State(nodes: new[] { Node("other") }, coverage: Truncated());

        Assert.That(Comparator().CompareState(left, right, relaxed).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), "content at or under a coinciding unknown region is masked out of the walk");
    }

    [Test]
    public void CoincidingRootTruncationComparesEqual()
    {
        CoverageMap Root() => CoverageMap.From(Array.Empty<CoverageEntry>(), maxEntries: 8, rootTruncated: true);
        var relaxed = Profile(requireCompleteForScope: false);
        var left = State(nodes: new[] { Node("alpha") }, coverage: Root());
        var right = State(nodes: new[] { Node("beta") }, coverage: Root());
        Assert.That(Comparator().CompareState(left, right, relaxed).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal), "the root marker covers every path");
    }

    [Test]
    public void AStaleSourceInsideACoincidingUnknownRegionStaysIncomparable()
    {
        CoverageMap WithStaleRegion() => CoverageMap.From(new[] { new CoverageEntry(new FieldPath("sources/inventory"), CoverageReason.Stale) }, maxEntries: 8);
        var relaxed = Profile(requireCompleteForScope: false);
        var stale = State(sources: new[] { Source("inventory", omission: CoverageReason.Stale) }, coverage: WithStaleRegion());

        var result = Comparator().CompareState(stale, stale, relaxed);
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(OutcomeReason.Stale));
    }

    [Test]
    public void AMaximumLengthAuthorKeyStillProducesAReportableDivergence()
    {
        var longKey = new string('k', 1024);
        var left = State(nodes: new[] { Node(longKey) });
        var result = Comparator().CompareState(left, State(), Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(result.Diff!.Entries[0].DetailCode, Is.EqualTo("NodeMissing"));
    }

    [Test]
    public void CapabilityIdsAroundTheCanonicalSeparatorMergeCorrectly()
    {
        var a = new CapabilityId("a");
        var a0 = new CapabilityId("a0");
        var left = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(a, true), new ObservedCapability(a0, true) }) });
        var right = State(nodes: new[] { Node("save", capabilities: new[] { new ObservedCapability(a, true) }) });

        var result = Comparator().CompareState(left, right, Profile());
        Assert.That(result.Diff!.Entries.Length, Is.EqualTo(1), "exactly the one absent capability");
        Assert.That(result.Diff.Entries[0].DetailCode, Is.EqualTo("CapabilityMissing"));
        Assert.That(result.Diff.Entries[0].Path, Is.EqualTo("nodes/save/capabilities/a0"));
    }

    [Test]
    public void ADomainMismatchBetweenTheSidesIsIncomparable()
    {
        var otherDomain = new ObservationSnapshot(new ObservationBasis("incarnation-1", 5, RecordViewId, "agent-domain", "root"), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        var result = Comparator().CompareState(State(), otherDomain, Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(new OutcomeReason("ViewMismatch")), "different exposures are not the same observation surface");
    }

    [Test]
    public void ABasisOutsideTheProfileIsIncomparable()
    {
        var otherView = new ObservationSnapshot(new ObservationBasis("incarnation-1", 5, "other", RecordDomain, "root"), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        var result = Comparator().CompareState(otherView, State(), Profile());
        Assert.That(result.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(result.IncomparableReason, Is.EqualTo(new OutcomeReason("ViewMismatch")));
    }

    [Test]
    public void TemporalLegsAreNotCompared()
    {
        var later = new ObservationSnapshot(new ObservationBasis("incarnation-2", 99, RecordViewId, RecordDomain, "root"), Representative().Nodes, Representative().Sources, CoverageMap.Full);
        Assert.That(Comparator().CompareState(Representative(), later, Profile()).Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
    }

    [Test]
    public void DiffEntriesFollowComparisonOrder()
    {
        var left = State(nodes: new[] { Node("alpha", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("a"), false) }), Node("beta") }, sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(1L)) }) });
        var right = State(nodes: new[] { Node("alpha", attributes: new[] { new ObservedAttribute("label", FieldValue.Of("b"), false) }) }, sources: new[] { Source("inventory", fields: new[] { new NamedField("count", FieldValue.Of(2L)) }) });
        var result = Comparator().CompareState(left, right, Profile());
        var paths = new List<string>();
        foreach (var entry in result.Diff!.Entries)
        {
            paths.Add(entry.Path);
        }

        Assert.That(paths, Is.EqualTo(_expected2));
    }
}
