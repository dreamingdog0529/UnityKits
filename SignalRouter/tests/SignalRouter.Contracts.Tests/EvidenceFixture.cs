using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace UnityKits.SignalRouter.Contracts.Tests;

// このフィクスチャはEvidenceSemanticsから独立させる。テストの期待結果は仕様の文字どおりの書き写しで、本番の分類器から導かないため
internal sealed class EvidenceFixture
{
    private readonly List<EvidenceCut> _cuts = new();
    private readonly Dictionary<string, LogicalOrder> _logicalOrders = new();
    private readonly Dictionary<string, bool> _permits = new();
    private ulong _nextSequence = 1;
    private ulong _nextLogicalOrder = 1;

    internal EvidenceSequence LastSequence => new(_nextSequence - 1);

    internal EvidenceFixture Open()
    {
        _cuts.Add(EvidenceCut.RecordingOpened(NextSequence(), TestData.ComparisonProfile, TestData.RecordView, new RedactionPolicyId("default-redaction"), ImmutableArray.CreateRange(new[] { new CompletionBinding(TestData.Capability, TestData.CompletionProfile) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray.CreateRange(new[] { TestData.Predicate }), TestData.Incarnation, TestData.Content("base")));
        return this;
    }

    internal EvidenceFixture Admit(string request, Causality? causality = null, ulong? order = null)
    {
        var logicalOrder = order.HasValue ? new LogicalOrder(order.Value) : new LogicalOrder(_nextLogicalOrder++);
        _logicalOrders[request] = logicalOrder;
        _cuts.Add(EvidenceCut.AdmissionCut(NextSequence(), TestData.Request(request), logicalOrder, TestData.Fingerprint(request), TestData.Invocation(request), TestData.Recorded(request), TestData.KeyedTarget($"key-{request}"), TestData.Envelope(causality)));
        return this;
    }

    internal EvidenceFixture Permit(string request)
    {
        _permits[request] = true;
        _cuts.Add(EvidenceCut.EffectPermit(NextSequence(), TestData.Request(request), OrderOf(request), new SourceRevision(_nextSequence), TestData.Content($"before-{request}"), reusedCheckpointBlob: false));
        return this;
    }

    internal EvidenceFixture Terminal(string request, InteractionOutcome outcome, OutcomeReason? rejectionReason = null, OutcomeReason? faultCode = null, CancellationPhase? cancellationPhase = null, ImmutableArray<ContinuationCommitment>? continuations = null)
    {
        var effectPermitted = _permits.ContainsKey(request);
        var cancellation =
            cancellationPhase.HasValue ? TestData.Cancellation(cancellationPhase.Value)
            : outcome == InteractionOutcome.Cancelled ? TestData.Cancellation(effectPermitted ? CancellationPhase.DuringEffect : CancellationPhase.BeforeEffect)
            : null;
        _cuts.Add(EvidenceCut.TerminalCut(NextSequence(), TestData.Request(request), OrderOf(request), outcome, effectPermitted, TestData.Content($"after-{request}"), rejectionReason ?? (outcome == InteractionOutcome.Rejected ? OutcomeReason.RequestIdConflict : null), faultCode ?? (outcome == InteractionOutcome.Faulted && effectPermitted ? new OutcomeReason("AppFault") : null), outcome == InteractionOutcome.Succeeded ? TestData.Completion() : null, postcondition: null, cancellation, continuations));
        return this;
    }

    internal EvidenceFixture Barrier(ulong lastKnownCleanCut, ulong firstObservedCut, params string[] contaminatedRequests)
    {
        _cuts.Add(EvidenceCut.ExternalMutationBarrier(NextSequence(), new EvidenceSequence(lastKnownCleanCut), new EvidenceSequence(firstObservedCut), new SourceRevision(_nextSequence), "external-source", ImmutableArray.CreateRange(contaminatedRequests.Select(TestData.Request))));
        return this;
    }

    internal EvidenceFixture Arm(string operation)
    {
        _cuts.Add(EvidenceCut.PredicateArmed(NextSequence(), TestData.Operation(operation), TestData.Predicate, TestData.Arguments(operation), TestData.Fingerprint(operation), TestData.RecordView, "root", Causality.Root(), new ViewSequence(1)));
        return this;
    }

    internal EvidenceFixture Resolve(string operation, PredicateResolution resolution)
    {
        _cuts.Add(EvidenceCut.PredicateResolved(NextSequence(), TestData.Operation(operation), resolution, TestData.Content($"resolved-{operation}"), new ViewSequence(2)));
        return this;
    }

    internal EvidenceFixture Assertion(PredicateEvaluationOutcome outcome, string seed = "assertion")
    {
        _cuts.Add(EvidenceCut.AssertionEvaluated(NextSequence(), TestData.Incarnation, new SourceRevision(_nextSequence), TestData.RecordView, stateSourceTableVersion: 1, scope: "root", new SecurityDomainId("record"), TestData.Content($"snapshot-{seed}"), completeForScope: true, TestData.Predicate, TestData.Arguments(seed), ImmutableArray.CreateRange(new[] { new ClauseEvaluation("clause-1", "true", outcome.Kind == PredicateEvaluationKind.Satisfied ? "true" : "false") }), outcome, ImmutableArray<string>.Empty));
        return this;
    }

    internal EvidenceFixture Close(RecordingCloseReason? reason = null, long? declaredEventCountOverride = null, bool omitReachableContentId = false, bool extraDeclaredContentId = false)
    {
        var finalCheckpoint = TestData.Content("final");
        var reachable = new List<ContentId> { finalCheckpoint };
        foreach (var cut in _cuts)
        {
            switch (cut)
            {
                case EvidenceCut opened when opened.Kind == EvidenceCutKind.RecordingOpened:
                    reachable.Add(opened.BaseSnapshot);
                    break;
                case EvidenceCut permit when permit.Kind == EvidenceCutKind.EffectPermit:
                    reachable.Add(permit.BeforeView);
                    break;
                case EvidenceCut terminal when terminal.Kind == EvidenceCutKind.TerminalCut:
                    reachable.Add(terminal.AfterView);
                    break;
                case EvidenceCut resolved when resolved.Kind == EvidenceCutKind.PredicateResolved:
                    reachable.Add(resolved.WitnessOrFinalObservation);
                    break;
                case EvidenceCut assertion when assertion.Kind == EvidenceCutKind.AssertionEvaluated:
                    reachable.Add(assertion.Snapshot);
                    break;
            }
        }

        if (omitReachableContentId)
        {
            reachable.RemoveAt(reachable.Count - 1);
        }

        if (extraDeclaredContentId)
        {
            reachable.Add(TestData.Content("surplus-never-referenced"));
        }

        _cuts.Add(EvidenceCut.RecordingClosed(NextSequence(), reason ?? RecordingCloseReason.Completed, declaredEventCountOverride ?? _cuts.Count + 1, finalCheckpoint, ImmutableArray.CreateRange(reachable.Distinct())));
        return this;
    }

    internal EvidenceFixture Append(Func<EvidenceSequence, EvidenceCut> factory)
    {
        _cuts.Add(factory(NextSequence()));
        return this;
    }

    internal LogicalOrder OrderOf(string request) => _logicalOrders.TryGetValue(request, out var order) ? order : new LogicalOrder(_nextLogicalOrder++);

    internal EvidenceSequence SequenceOfPermit(string request) => _cuts.Where(cut => cut.Kind == EvidenceCutKind.EffectPermit).First(cut => cut.RequestId == TestData.Request(request)).Sequence;

    internal EvidenceSequence SequenceOfArmed(string operation) => _cuts.Where(cut => cut.Kind == EvidenceCutKind.PredicateArmed).First(cut => cut.OperationId == TestData.Operation(operation)).Sequence;

    internal ArtifactFacts Build(bool baseSnapshotDurable = true, bool externalIntegrityFailure = false) => new(baseSnapshotDurable, ImmutableArray.CreateRange(_cuts), externalIntegrityFailure);

    private EvidenceSequence NextSequence() => new(_nextSequence++);
}
