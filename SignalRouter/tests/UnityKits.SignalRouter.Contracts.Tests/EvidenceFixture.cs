using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace UnityKits.SignalRouter.Tests;

// このフィクスチャはEvidenceRulesから独立させる。テストの期待結果は仕様の文字どおりの書き写しで、本番の分類器から導かないため
internal sealed class EvidenceFixture
{
    private readonly List<EvidenceCheckpoint> _checkpoints = new();
    private readonly Dictionary<string, long> _logicalOrders = new();
    private readonly Dictionary<string, bool> _dispatches = new();
    private long _nextSequence = 1;
    private long _nextLogicalOrder = 1;

    internal long LastSequence => _nextSequence - 1;

    internal EvidenceFixture Open()
    {
        _checkpoints.Add(EvidenceCheckpoint.RecordingOpened(NextSequence(), TestData.ComparisonProfileId, TestData.ComparisonProfileVersion, TestData.RecordViewId, TestData.RecordViewVersion, "default-redaction", ImmutableArray.CreateRange(new[] { new CompletionBinding(TestData.Capability, TestData.CompletionProfile) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray.CreateRange(new[] { TestData.Predicate }), TestData.InstanceId, TestData.Content("base")));
        return this;
    }

    internal EvidenceFixture Admit(string operation, Causality? causality = null, long? order = null)
    {
        var logicalOrder = order ?? _nextLogicalOrder++;
        _logicalOrders[operation] = logicalOrder;
        _checkpoints.Add(EvidenceCheckpoint.Admitted(NextSequence(), TestData.Operation(operation), logicalOrder, TestData.SemanticDigest(operation), TestData.Invocation(operation), TestData.Recorded(operation), TestData.KeyedTarget($"key-{operation}"), TestData.Context(causality)));
        return this;
    }

    internal EvidenceFixture Dispatch(string operation)
    {
        _dispatches[operation] = true;
        _checkpoints.Add(EvidenceCheckpoint.Dispatched(NextSequence(), TestData.Operation(operation), OrderOf(operation), _nextSequence, TestData.Content($"before-{operation}"), reusedCheckpointBlob: false));
        return this;
    }

    internal EvidenceFixture Terminal(string operation, InteractionOutcome outcome, OutcomeReason? rejectionReason = null, OutcomeReason? faultCode = null, CancellationPhase? cancellationPhase = null, ImmutableArray<PendingContinuation>? continuations = null)
    {
        var sideEffectDispatched = _dispatches.ContainsKey(operation);
        var cancellation =
            cancellationPhase.HasValue ? TestData.Cancellation(cancellationPhase.Value)
            : outcome == InteractionOutcome.Cancelled ? TestData.Cancellation(sideEffectDispatched ? CancellationPhase.DuringEffect : CancellationPhase.BeforeEffect)
            : null;
        _checkpoints.Add(EvidenceCheckpoint.Terminal(NextSequence(), TestData.Operation(operation), OrderOf(operation), outcome, sideEffectDispatched, TestData.Content($"after-{operation}"), rejectionReason ?? (outcome == InteractionOutcome.Rejected ? OutcomeReason.OperationIdConflict : null), faultCode ?? (outcome == InteractionOutcome.Faulted && sideEffectDispatched ? new OutcomeReason("AppFault") : null), outcome == InteractionOutcome.Succeeded ? TestData.Completion() : null, postcondition: null, cancellation, continuations));
        return this;
    }

    internal EvidenceFixture Barrier(long lastKnownCleanCheckpoint, long firstObservedCheckpoint, params string[] contaminatedOperations)
    {
        _checkpoints.Add(EvidenceCheckpoint.ExternalMutationBarrier(NextSequence(), lastKnownCleanCheckpoint, firstObservedCheckpoint, _nextSequence, "external-source", ImmutableArray.CreateRange(contaminatedOperations.Select(TestData.Operation))));
        return this;
    }

    internal EvidenceFixture Arm(string operation)
    {
        _checkpoints.Add(EvidenceCheckpoint.PredicateArmed(NextSequence(), TestData.Operation(operation), TestData.Predicate, TestData.ArgumentsDigest(operation), TestData.SemanticDigest(operation), TestData.RecordViewId, TestData.RecordViewVersion, "root", Causality.Root(), 1));
        return this;
    }

    internal EvidenceFixture Resolve(string operation, PredicateResolution resolution)
    {
        _checkpoints.Add(EvidenceCheckpoint.PredicateResolved(NextSequence(), TestData.Operation(operation), resolution, TestData.Content($"resolved-{operation}"), 2));
        return this;
    }

    internal EvidenceFixture Assertion(PredicateEvaluationOutcome outcome, string seed = "assertion")
    {
        _checkpoints.Add(EvidenceCheckpoint.AssertionEvaluated(NextSequence(), TestData.InstanceId, _nextSequence, TestData.RecordViewId, TestData.RecordViewVersion, stateSourceTableVersion: 1, scope: "root", "record", TestData.Content($"snapshot-{seed}"), completeForScope: true, TestData.Predicate, TestData.ArgumentsDigest(seed), ImmutableArray.CreateRange(new[] { new ClauseEvaluation("clause-1", "true", outcome.Kind == PredicateEvaluationKind.Satisfied ? "true" : "false") }), outcome, ImmutableArray<string>.Empty));
        return this;
    }

    internal EvidenceFixture Close(RecordingCloseReason? reason = null, long? declaredEventCountOverride = null, bool omitReachableDigest = false, bool extraDeclaredDigest = false)
    {
        var finalCheckpoint = TestData.Content("final");
        var reachable = new List<Digest> { finalCheckpoint };
        foreach (var checkpoint in _checkpoints)
        {
            switch (checkpoint.Kind)
            {
                case CheckpointKind.RecordingOpened:
                    reachable.Add(checkpoint.BaseSnapshotDigest);
                    break;
                case CheckpointKind.SideEffectDispatched:
                    reachable.Add(checkpoint.BeforeViewDigest);
                    break;
                case CheckpointKind.Terminal:
                    reachable.Add(checkpoint.AfterViewDigest);
                    break;
                case CheckpointKind.PredicateResolved:
                    reachable.Add(checkpoint.WitnessOrFinalObservation);
                    break;
                case CheckpointKind.AssertionEvaluated:
                    reachable.Add(checkpoint.SnapshotDigest);
                    break;
            }
        }

        if (omitReachableDigest)
        {
            reachable.RemoveAt(reachable.Count - 1);
        }

        if (extraDeclaredDigest)
        {
            reachable.Add(TestData.Content("surplus-never-referenced"));
        }

        _checkpoints.Add(EvidenceCheckpoint.RecordingClosed(NextSequence(), reason ?? RecordingCloseReason.Completed, declaredEventCountOverride ?? _checkpoints.Count + 1, finalCheckpoint, ImmutableArray.CreateRange(reachable.Distinct())));
        return this;
    }

    internal EvidenceFixture Append(Func<long, EvidenceCheckpoint> factory)
    {
        _checkpoints.Add(factory(NextSequence()));
        return this;
    }

    internal long OrderOf(string operation) => _logicalOrders.TryGetValue(operation, out var order) ? order : _nextLogicalOrder++;

    internal long SequenceOfDispatch(string operation) => _checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.SideEffectDispatched).First(checkpoint => checkpoint.OperationId == TestData.Operation(operation)).Sequence;

    internal long SequenceOfArmed(string operation) => _checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateArmed).First(checkpoint => checkpoint.OperationId == TestData.Operation(operation)).Sequence;

    internal SessionFacts Build(bool baseSnapshotDurable = true, bool externalIntegrityFailure = false) => new(baseSnapshotDurable, ImmutableArray.CreateRange(_checkpoints), externalIntegrityFailure);

    private long NextSequence() => _nextSequence++;
}
