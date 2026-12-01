using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalRouter.Contracts.Tests;

/// <summary>
/// guarantees.md のものさしのテスト用に、証拠のカットの列を作るものです。このフィクスチャは、
/// わざと <see cref="EvidenceSemantics"/> から独立させてあります。テストの期待結果は仕様の
/// 文字どおりの書き写しで、本番の分類器から導いたりはしません。なので、あとの層（カーネルや
/// 記録や TCK）が、このフィクスチャをブラックボックスの入力として再利用できます。
///
/// </summary>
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
        _cuts.Add(
            new RecordingOpened(
                NextSequence(),
                TestData.ComparisonProfile,
                TestData.RecordView,
                new RedactionPolicyId("default-redaction"),
                ValueArray<CompletionBinding>.From(
                    new[] { new CompletionBinding(TestData.Capability, TestData.CompletionProfile) }
                ),
                ValueArray<StateSourceBinding>.Empty,
                ValueArray<PredicateContractRef>.From(new[] { TestData.Predicate }),
                TestData.Incarnation,
                TestData.Content("base")
            )
        );
        return this;
    }

    internal EvidenceFixture Admit(string request, Causality? causality = null, ulong? order = null)
    {
        var logicalOrder = order.HasValue
            ? new LogicalOrder(order.Value)
            : new LogicalOrder(_nextLogicalOrder++);
        _logicalOrders[request] = logicalOrder;
        _cuts.Add(
            new AdmissionCut(
                NextSequence(),
                TestData.Request(request),
                logicalOrder,
                TestData.Fingerprint(request),
                TestData.Invocation(request),
                TestData.Recorded(request),
                TestData.KeyedTarget($"key-{request}"),
                TestData.Envelope(causality)
            )
        );
        return this;
    }

    internal EvidenceFixture Permit(string request)
    {
        _permits[request] = true;
        _cuts.Add(
            new EffectPermit(
                NextSequence(),
                TestData.Request(request),
                OrderOf(request),
                new SourceRevision(_nextSequence),
                TestData.Content($"before-{request}"),
                reusedCheckpointBlob: false
            )
        );
        return this;
    }

    internal EvidenceFixture Terminal(
        string request,
        InteractionOutcome outcome,
        RejectionReason? rejectionReason = null,
        FaultCode? faultCode = null,
        CancellationPhase? cancellationPhase = null,
        ValueArray<ContinuationCommitment>? continuations = null
    )
    {
        var effectPermitted = _permits.ContainsKey(request);
        var cancellation =
            cancellationPhase.HasValue ? TestData.Cancellation(cancellationPhase.Value)
            : outcome == InteractionOutcome.Cancelled
                ? TestData.Cancellation(
                    effectPermitted
                        ? CancellationPhase.DuringEffect
                        : CancellationPhase.BeforeEffect
                )
            : null;
        _cuts.Add(
            new TerminalCut(
                NextSequence(),
                TestData.Request(request),
                OrderOf(request),
                outcome,
                effectPermitted,
                TestData.Content($"after-{request}"),
                rejectionReason
                    ?? (
                        outcome == InteractionOutcome.Rejected
                            ? RejectionReason.RequestIdConflict
                            : null
                    ),
                faultCode
                    ?? (
                        outcome == InteractionOutcome.Faulted && effectPermitted
                            ? new FaultCode("AppFault")
                            : null
                    ),
                outcome == InteractionOutcome.Succeeded ? TestData.Completion() : null,
                postcondition: null,
                cancellation,
                continuations
            )
        );
        return this;
    }

    internal EvidenceFixture Barrier(
        ulong lastKnownCleanCut,
        ulong firstObservedCut,
        params string[] contaminatedRequests
    )
    {
        _cuts.Add(
            new ExternalMutationBarrier(
                NextSequence(),
                new EvidenceSequence(lastKnownCleanCut),
                new EvidenceSequence(firstObservedCut),
                new SourceRevision(_nextSequence),
                "external-source",
                ValueArray<RequestId>.From(contaminatedRequests.Select(TestData.Request))
            )
        );
        return this;
    }

    internal EvidenceFixture Arm(string operation)
    {
        _cuts.Add(
            new PredicateArmed(
                NextSequence(),
                TestData.Operation(operation),
                TestData.Predicate,
                TestData.Arguments(operation),
                TestData.Fingerprint(operation),
                TestData.RecordView,
                "root",
                Causality.Root(),
                new ViewSequence(1)
            )
        );
        return this;
    }

    internal EvidenceFixture Resolve(string operation, PredicateResolution resolution)
    {
        _cuts.Add(
            new PredicateResolved(
                NextSequence(),
                TestData.Operation(operation),
                resolution,
                TestData.Content($"resolved-{operation}"),
                new ViewSequence(2)
            )
        );
        return this;
    }

    internal EvidenceFixture Assertion(
        PredicateEvaluationOutcome outcome,
        string seed = "assertion"
    )
    {
        _cuts.Add(
            new AssertionEvaluated(
                NextSequence(),
                TestData.Incarnation,
                new SourceRevision(_nextSequence),
                TestData.RecordView,
                stateSourceTableVersion: 1,
                scope: "root",
                new SecurityDomainId("record"),
                TestData.Content($"snapshot-{seed}"),
                completeForScope: true,
                TestData.Predicate,
                TestData.Arguments(seed),
                ValueArray<ClauseEvaluation>.From(
                    new[]
                    {
                        new ClauseEvaluation(
                            "clause-1",
                            "true",
                            outcome.Kind == PredicateEvaluationKind.Satisfied ? "true" : "false"
                        ),
                    }
                ),
                outcome,
                ValueArray<string>.Empty
            )
        );
        return this;
    }

    internal EvidenceFixture Close(
        RecordingCloseReason? reason = null,
        long? declaredEventCountOverride = null,
        bool omitReachableContentId = false,
        bool extraDeclaredContentId = false
    )
    {
        var finalCheckpoint = TestData.Content("final");
        var reachable = new List<ContentId> { finalCheckpoint };
        foreach (var cut in _cuts)
        {
            switch (cut)
            {
                case RecordingOpened opened:
                    reachable.Add(opened.BaseSnapshot);
                    break;
                case EffectPermit permit:
                    reachable.Add(permit.BeforeView);
                    break;
                case TerminalCut terminal:
                    reachable.Add(terminal.AfterView);
                    break;
                case PredicateResolved resolved:
                    reachable.Add(resolved.WitnessOrFinalObservation);
                    break;
                case AssertionEvaluated assertion:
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

        _cuts.Add(
            new RecordingClosed(
                NextSequence(),
                reason ?? RecordingCloseReason.Completed,
                declaredEventCountOverride ?? _cuts.Count + 1,
                finalCheckpoint,
                ValueArray<ContentId>.From(reachable.Distinct())
            )
        );
        return this;
    }

    internal EvidenceFixture Append(Func<EvidenceSequence, EvidenceCut> factory)
    {
        _cuts.Add(factory(NextSequence()));
        return this;
    }

    internal LogicalOrder OrderOf(string request) =>
        _logicalOrders.TryGetValue(request, out var order)
            ? order
            : new LogicalOrder(_nextLogicalOrder++);

    internal EvidenceSequence SequenceOfPermit(string request) =>
        _cuts
            .OfType<EffectPermit>()
            .First(cut => cut.RequestId == TestData.Request(request))
            .Sequence;

    internal EvidenceSequence SequenceOfArmed(string operation) =>
        _cuts
            .OfType<PredicateArmed>()
            .First(cut => cut.OperationId == TestData.Operation(operation))
            .Sequence;

    internal ArtifactFacts Build(
        bool baseSnapshotDurable = true,
        bool externalIntegrityFailure = false
    ) => new(baseSnapshotDurable, ValueArray<EvidenceCut>.From(_cuts), externalIntegrityFailure);

    private EvidenceSequence NextSequence() => new(_nextSequence++);
}
