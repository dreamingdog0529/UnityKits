using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class ObservationBudgetTests
{
    private static readonly ViewContractRef _agentView = new(new ViewContractId("agent-standard"), new ContractVersion(1, 0));

    private static readonly ExposurePolicy _visibleToAgent = new(ImmutableArray.CreateRange(new[] { KernelFixture._agentDomain }));

    private static void RegisterButtons(KernelFixture fixture, int count)
    {
        for (var i = 0; i < count; i++)
        {
            fixture.Runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("extra-" + i), NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, _visibleToAgent));
        }
    }

    [Test]
    public void AnOverBudgetSnapshotIsTruncatedHonestlyNeverSilently()
    {
        var fixture = new KernelFixture(observationBudgetNodes: 3, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        RegisterButtons(fixture, 6);
        fixture.Runtime.Start(fixture.Executor);

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(_agentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();

        var snapshot = observer.Pinned.Single().Snapshot;
        Assert.That(snapshot.Materialization.Nodes.Length, Is.EqualTo(3), "deterministic ordinal cut");
        Assert.That(snapshot.Snapshot.Coverage.RootTruncated, Is.True);
        var missingKey = snapshot.Materialization.Nodes.Any(node => node.Key.Value == "save") ? "unreachable" : "save";
        Assert.That(snapshot.Lookup.Lookup(new FieldPath($"nodes/{missingKey}/attributes/label")), Is.EqualTo(FieldLookup.Incomplete(CoverageReason.BudgetTruncated)), "an unmaterialized region answers its reason, never a fabricated absence");
    }

    [Test]
    public void MidAdvanceBudgetPressureDefersAndRestartsAgainstAFreshBudget()
    {
        var fixture = new KernelFixture(observationBudgetNodes: 4, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        RegisterButtons(fixture, 3);
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();

        var first = new RecordingSnapshotObserver();
        var second = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(_agentView, KernelFixture._agent, "root", first);
        fixture.Runtime.Control.RequestSnapshot(_agentView, KernelFixture._agent, "root", second);
        var report = fixture.Advance();

        Assert.That(first.Pinned, Has.Count.EqualTo(1));
        Assert.That(first.Pinned.Single().Snapshot.Snapshot.Coverage.IsFull, Is.True);
        Assert.That(second.Pinned, Is.Empty, "deferred under mid-pump budget pressure");
        Assert.That(second.Refused, Is.Empty);
        Assert.That(report.WorkRemaining, Is.True, "the report reflects the deferred queue");

        fixture.Advance();
        Assert.That(second.Pinned, Has.Count.EqualTo(1), "served at the next pump's fresh budget");
        Assert.That(second.Pinned.Single().Snapshot.Snapshot.Coverage.IsFull, Is.True, "the restart delivered the complete snapshot the leftover budget could not");
    }

    private sealed class ScriptedSampledReader : ISampledSourceReader
    {
        internal SampledDocument? Reading { get; set; }

        public SampledDocument? Read() => Reading;
    }

    private static KernelFixture BuildWithSampledSource(ScriptedSampledReader reader, int maxObservationFieldBytes = 4096)
    {
        var fixture = new KernelFixture(maxObservationFieldBytes: maxObservationFieldBytes, start: false);
        fixture.Runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("sampled"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("sampled"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("phase", FieldType.String, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 256), StateSourceClass.Sampled, reader, freshnessBoundLogicalTime: 50));
        var probe = new RecordedPredicateRef(new RecordedPredicateId("phaseProbe"), new ContractVersion(1, 0));
        fixture.Runtime.Start(fixture.Executor);
        return fixture;
    }

    private static PredicateEvaluationOutcome ProbePhase(KernelFixture fixture)
    {
        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(new RecordedPredicateRef(new RecordedPredicateId("phaseProbe"), new ContractVersion(1, 0)), new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/sampled/phase"), ComparisonOperator.Eq, PredicateOperand.Of("loading"))) }))) }), KernelFixture._agent, observer));
        fixture.AdvanceUntilIdle();
        return observer.Results!.Value.Single().Outcome;
    }

    [Test]
    public void ANonConformingSampledReadingIsNeverPartiallyExposed()
    {
        var reader = new ScriptedSampledReader { Reading = new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("phase", FieldValue.Of("loading")), new NamedField("undeclared", FieldValue.Of(1L)) })), producedAtLogicalTime: 100) };
        var fixture = BuildWithSampledSource(reader);

        Assert.That(ProbePhase(fixture), Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.SourceUnavailable)));

        reader.Reading = new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("phase", FieldValue.Of(42L)) })), producedAtLogicalTime: 100);
        Assert.That(ProbePhase(fixture), Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.SourceUnavailable)), "a mistyped field is a contract violation, not a value");

        reader.Reading = new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("phase", FieldValue.Of("loading")) })), producedAtLogicalTime: 100);
        Assert.That(ProbePhase(fixture), Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
    }

    [Test]
    public void AnOversizedSourceFieldFollowsTheSamePerFieldCeiling()
    {
        var reader = new ScriptedSampledReader { Reading = new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("phase", FieldValue.Of("this-phase-name-exceeds-the-ceiling")) })), producedAtLogicalTime: 100) };
        var fixture = BuildWithSampledSource(reader, maxObservationFieldBytes: 8);

        Assert.That(ProbePhase(fixture), Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Incoverage)));
    }

    [Test]
    public void AnOversizedFieldSurfacesAsCoverageAndEvaluatesUnevaluable()
    {
        var fixture = new KernelFixture(maxObservationFieldBytes: 8, start: false);
        var longLabel = new RecordedPredicateRef(new RecordedPredicateId("longLabel"), new ContractVersion(1, 0));
        var longLabelDefinition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("this-value-is-longer-than-eight-units"))) }));
        fixture.Runtime.Start(fixture.Executor);
        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("this-value-is-longer-than-eight-units"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        var observer = new RecordingAssertionObserver();
        fixture.Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(longLabel, longLabelDefinition) }), KernelFixture._agent, observer));
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Results!.Value.Single().Outcome, Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Incoverage)), "an over-ceiling value is BudgetTruncated coverage, never a silent False");
    }
}
