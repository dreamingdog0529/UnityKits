using System;
using System.Collections.Generic;
using SignalRouter.AdapterSdk;
using SignalRouter.Comparison;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Replay
{
    public sealed class ReplayDriver
    {
        private readonly Codec.CanonicalState.CanonicalStateCodec _codec;
        private readonly SemanticComparator _comparator;
        private bool _executed;

        public ReplayDriver(
            Codec.CanonicalState.CanonicalStateCodec codec,
            ComparisonVocabulary vocabulary
        )
        {
            this._codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _comparator = new SemanticComparator(
                vocabulary ?? throw new ArgumentNullException(nameof(vocabulary))
            );
        }

        public ReplayReport Execute(
            ReplayPlan plan,
            ReplayAllowlist allowlist,
            IReplayEnvironmentFactory factory,
            ISecretReferenceResolver? secretResolver,
            byte[] redactionKey,
            ReplayMode mode
        )
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (allowlist == null)
            {
                throw new ArgumentNullException(nameof(allowlist));
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            if (redactionKey == null)
            {
                // 共有された秘匿の材料です (ADR 0015)。ホストは記録側の実行環境の
                // 鍵を提供します。解決された秘密が、記録された鍵付きダイジェストに
                // 対して再ダイジェストできるようにするためです。
                throw new ArgumentNullException(nameof(redactionKey));
            }

            if (_executed)
            {
                throw new InvalidOperationException("A replay driver executes exactly once.");
            }

            _executed = true;

            var capture = new ReplayCaptureCoordinator(plan.Profile.RecordView, plan.Profile.Scope);
            using var environment = factory.Create(plan.Opened, capture);
            var run = new Run(
                this,
                plan,
                allowlist,
                environment,
                capture,
                secretResolver,
                redactionKey,
                mode
            );
            return run.Execute();
        }

        private sealed class Run
        {
            private readonly ReplayDriver _driver;
            private readonly ReplayPlan _plan;
            private readonly ReplayAllowlist _allowlist;
            private readonly IReplayEnvironment _environment;
            private readonly KernelRuntime _runtime;
            private readonly ReplayCaptureCoordinator _capture;
            private readonly ISecretReferenceResolver? _secrets;
            private readonly byte[] _redactionKey;
            private readonly ReplayMode _mode;
            private readonly Dictionary<RequestId, ReplayEntry> _entriesByRequest =
                new Dictionary<RequestId, ReplayEntry>();
            private readonly Dictionary<RequestId, SubmissionProbe> _probes =
                new Dictionary<RequestId, SubmissionProbe>();

            // 記録されたもの → 双子のリクエスト id です。再提出されたルートでは
            // そのまま、双子自身が受け入れる継続の子では結び直します (§5.8)。
            private readonly Dictionary<RequestId, RequestId> _requestMap =
                new Dictionary<RequestId, RequestId>();

            internal Run(
                ReplayDriver driver,
                ReplayPlan plan,
                ReplayAllowlist allowlist,
                IReplayEnvironment environment,
                ReplayCaptureCoordinator capture,
                ISecretReferenceResolver? secrets,
                byte[] redactionKey,
                ReplayMode mode
            )
            {
                this._driver = driver;
                this._plan = plan;
                this._allowlist = allowlist;
                this._environment = environment;
                _runtime = environment.Runtime;
                this._capture = capture;
                this._secrets = secrets;
                this._redactionKey = redactionKey;
                this._mode = mode;
                for (var index = 0; index < plan.Entries.Count; index++)
                {
                    _entriesByRequest[plan.Entries[index].Request] = plan.Entries[index];
                }
            }

            internal ReplayReport Execute()
            {
                var cuts = _plan.Reading.Cuts;
                for (var index = 0; index < cuts.Count; index++)
                {
                    var cut = cuts[index];
                    if (_plan.Stop != null && !(cut.Sequence < _plan.Stop.Position))
                    {
                        // 計画された停止より前は、どれも Equal でした。停止そのものは
                        // 事前スキャンの判定です。
                        return ReplayReport.StoppedByPlan(_plan.Stop);
                    }

                    var report = cut switch
                    {
                        RecordingOpened opened => CompareBase(opened),
                        AdmissionCut admission => ReplayAdmission(admission),
                        EffectPermit permit => ComparePermit(permit),
                        TerminalCut terminal => CompareTerminal(terminal),
                        PredicateArmed _ => null,
                        PredicateResolved resolved => ReevaluateWait(resolved),
                        AssertionEvaluated assertion => ReevaluateAssertion(assertion),
                        RecordingClosed closed => CompareFinal(closed),
                        _ => null,
                    };
                    if (report != null)
                    {
                        return report;
                    }
                }

                return ReplayReport.AllEqual();
            }

            private ReplayReport? CompareBase(RecordingOpened opened)
            {
                var recorded = DecodeBlob(opened.BaseSnapshot, default);
                var twin = MaterializeTwinView();
                return CompareStates(
                    opened.Sequence,
                    "BaseState",
                    recorded,
                    opened.BaseSnapshot,
                    twin
                );
            }

            private ReplayReport? CompareFinal(RecordingClosed closed)
            {
                var recorded = DecodeBlob(closed.FinalCheckpoint, default);
                var twin = MaterializeTwinView();
                return CompareStates(
                    closed.Sequence,
                    "FinalState",
                    recorded,
                    closed.FinalCheckpoint,
                    twin
                );
            }

            private ReplayReport? ReplayAdmission(AdmissionCut admission)
            {
                var entry = _entriesByRequest[admission.RequestId];
                if (admission.Envelope.Causality.Kind == CausalityKind.Continuation)
                {
                    // 継続の子は、親の完了が生んだときに、双子自身が受け入れます。
                    // 再提出されることはありません。
                    return AwaitContinuationAdmission(admission);
                }

                var payloadFailure = TryBuildPayload(admission, out var payload);
                if (payloadFailure != null)
                {
                    // 影響する項目の前で止まります (ADR 0015)。何も提出されて
                    // おらず、順序も消費されていません。
                    return ReplayReport.Diverged(admission.Sequence, payloadFailure, null);
                }

                _requestMap[admission.RequestId] = admission.RequestId;
                var probe = new SubmissionProbe();
                _probes[admission.RequestId] = probe;
                _runtime.Ingress.Submit(
                    new IntentSubmission(
                        admission.RequestId,
                        admission.Invocation.Contract,
                        TargetReference.ForKey(admission.ResolvedTarget.AuthorKey!.Value),
                        payload,
                        admission.Envelope,
                        probe
                    )
                );

                if (entry.Kind == ReplayEntryKind.PreCancelled)
                {
                    // 合成された事前キャンセル済みのトークンです (guarantees.md §5.7)。
                    // 受け入れだけの手順は決定的に受け入れます。フレームは動かず、
                    // 効果が始まることもありません。そのあと、やり取りがまだ
                    // 待っている間にキャンセルが届きます。
                    _environment.AdvanceAdmissionOnly();
                    _runtime.Control.RequestCancel(admission.RequestId);
                }

                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    PumpUntil(() => probe.Answered || HasTerminal(admission.RequestId));

                    // 受け入れのあとの拒否でも、E2 の同一性は残ります。双子が
                    // 断る前に受け入れていたら、フィンガープリントが一致しないと
                    // いけません。
                    if (
                        _capture.TryGet(admission.RequestId, out var rejectedCapture)
                        && rejectedCapture.Admission != null
                        && !rejectedCapture.Admission.Fingerprint.Equals(admission.Fingerprint)
                    )
                    {
                        return ReplayReport.Diverged(
                            admission.Sequence,
                            "AdmissionFingerprint",
                            null
                        );
                    }

                    return null;
                }

                // 受け入れだけの刻みです。記録されたカットが、この E2 と項目の
                // 効果の間に置かれていることがあります (効果が保留の間に評価された
                // 表明など)。ここで粗く刻んでしまうと、ドライバーがそれらの位置を
                // 比べる前に効果が動いてしまいます。
                PumpUntilAdmitted(() =>
                    probe.Answered
                    || (
                        _capture.TryGet(admission.RequestId, out var captured)
                        && captured.Admission != null
                    )
                );
                if (probe.RejectionReason != null)
                {
                    return ReplayReport.Diverged(
                        admission.Sequence,
                        "AdmissionRefused",
                        ReasonDiff(
                            "entries/" + admission.RequestId.Value,
                            "accepted",
                            probe.RejectionReason.Value.Value
                        )
                    );
                }

                _capture.TryGet(admission.RequestId, out var entry2);
                if (!entry2.Admission!.Fingerprint.Equals(admission.Fingerprint))
                {
                    // 不一致が1つあれば、同一性の全体を覆います。能力と対象と、
                    // 秘匿された引数のダイジェストです。置き換えられた秘密は、
                    // 鍵付きダイジェストを通してここに表れます
                    // (guarantees.md §5.2; ADR 0015)。
                    return ReplayReport.Diverged(admission.Sequence, "AdmissionFingerprint", null);
                }

                return null;
            }

            private ReplayReport? AwaitContinuationAdmission(AdmissionCut admission)
            {
                var link = admission.Envelope.Causality.Continuation!.Value;
                PumpUntil(() => FindContinuation(link) != null);
                var captured = FindContinuation(link)!;
                if (!captured.Fingerprint.Equals(admission.Fingerprint))
                {
                    return ReplayReport.Diverged(
                        admission.Sequence,
                        "ContinuationFingerprint",
                        null
                    );
                }

                // (親, 序数) で結びます。id では結びません (guarantees.md §5.8)。
                // 双子の子の id は双子自身のもので、あとのカットは対応表を通して
                // 解決します。
                _requestMap[admission.RequestId] = captured.Request;
                return null;
            }

            private AdmissionEvidence? FindContinuation(ContinuationLink link)
            {
                for (var index = 0; index < _capture.AdmissionOrder.Count; index++)
                {
                    if (
                        _capture.TryGet(_capture.AdmissionOrder[index], out var captured)
                        && captured.Admission != null
                        && captured.Admission.Envelope.Causality.Kind == CausalityKind.Continuation
                        && captured.Admission.Envelope.Causality.Continuation!.Value.Equals(link)
                    )
                    {
                        return captured.Admission;
                    }
                }

                return null;
            }

            private string? TryBuildPayload(AdmissionCut admission, out InvocationPayload payload)
            {
                var fields = new NamedField[admission.Arguments.Fields.Count];
                for (var index = 0; index < admission.Arguments.Fields.Count; index++)
                {
                    var argument = admission.Arguments.Fields[index];
                    if (argument.IsSecret)
                    {
                        if (
                            _secrets == null
                            || !_secrets.TryResolve(
                                argument.Secret,
                                argument.SecretValueDigest,
                                out var resolved
                            )
                        )
                        {
                            payload = InvocationPayload.Empty;
                            return "SecretUnresolvable";
                        }

                        // 記録された鍵付きダイジェストに対する、明示的な再ダイジェスト
                        // です。項目が実行される前に行います (ADR 0015)。置き換えられた
                        // 秘密はここで止まります。静かな置き換えはしませんし、
                        // 受け入れが消費されることもありません。
                        if (
                            !InvocationCanonicalizer
                                .SensitiveValueDigest(_redactionKey, resolved)
                                .Equals(argument.SecretValueDigest)
                        )
                        {
                            payload = InvocationPayload.Empty;
                            return "SecretDigestMismatch";
                        }

                        fields[index] = new NamedField(argument.Name, resolved);
                    }
                    else
                    {
                        fields[index] = new NamedField(argument.Name, argument.Value);
                    }
                }

                payload = new InvocationPayload(ValueArray<NamedField>.From(fields));
                return null;
            }

            private ReplayReport? ComparePermit(EffectPermit permit)
            {
                var twinId = MapId(permit.RequestId);
                PumpUntil(() =>
                    _capture.TryGet(twinId, out var captured)
                    && (captured.Before != null || captured.MaterializationFailed)
                );
                _capture.TryGet(twinId, out var entry);
                if (entry.Before == null)
                {
                    throw new InvalidOperationException(
                        "The twin's before view did not materialize."
                    );
                }

                var recorded = DecodeBlob(permit.BeforeView, permit.Watermark);
                return CompareStates(
                    permit.Sequence,
                    "BeforeState",
                    recorded,
                    permit.BeforeView,
                    entry.Before
                );
            }

            private RequestId MapId(RequestId recorded) =>
                _requestMap.TryGetValue(recorded, out var twin) ? twin : recorded;

            private ReplayReport? CompareTerminal(TerminalCut terminal)
            {
                var entry = _entriesByRequest[terminal.RequestId];
                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    return CompareRejectedTerminal(terminal);
                }

                var twinId = MapId(terminal.RequestId);
                PumpUntil(() =>
                    _capture.TryGet(twinId, out var captured) && captured.Terminal != null
                );
                _capture.TryGet(twinId, out var twin);
                var observed = twin.Terminal!;

                if (observed.Outcome != terminal.Outcome)
                {
                    return ReplayReport.Diverged(
                        terminal.Sequence,
                        "TerminalOutcome",
                        ReasonDiff(
                            "entries/" + terminal.RequestId.Value,
                            terminal.Outcome.ToString(),
                            observed.Outcome.ToString()
                        )
                    );
                }

                if (observed.EffectPermitted != terminal.EffectPermitted)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "EffectPermitted", null);
                }

                if (!Nullable.Equals(observed.FaultCode, terminal.FaultCode))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "FaultCode", null);
                }

                if (!Equals(observed.Completion, terminal.CompletionEvidence))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "CompletionEvidence", null);
                }

                if (!Nullable.Equals(observed.Postcondition, terminal.Postcondition))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "Postcondition", null);
                }

                var commitments = CompareCommitments(terminal, observed);
                if (commitments != null)
                {
                    return commitments;
                }

                // Cancelled でない終端についているキャンセルは、厳密な比較の外にある
                // タイミングのメタデータです (guarantees.md §5.7)。ここでの Cancelled の
                // 終端は、事前スキャンの作りとして BeforeEffect です。
                if (
                    terminal.Outcome == InteractionOutcome.Cancelled
                    && observed.Cancellation?.Phase != terminal.Cancellation!.Phase
                )
                {
                    return ReplayReport.Diverged(terminal.Sequence, "CancellationPhase", null);
                }

                if (twin.MaterializationFailed && twin.After == null)
                {
                    throw new InvalidOperationException(
                        "The twin's after view did not materialize."
                    );
                }

                var after = twin.After;
                if (after == null)
                {
                    // 拒否に似た終端は、保持された根拠を残しません。現在のビューが
                    // 後の状態です。
                    after = MaterializeTwinView();
                }

                var recorded = DecodeBlob(terminal.AfterView, default);
                return CompareStates(
                    terminal.Sequence,
                    "AfterState",
                    recorded,
                    terminal.AfterView,
                    after
                );
            }

            private ReplayReport? CompareRejectedTerminal(TerminalCut terminal)
            {
                _probes.TryGetValue(terminal.RequestId, out var probe);
                _capture.TryGet(MapId(terminal.RequestId), out var twin);
                var observedReason = twin?.Terminal?.RejectionReason ?? probe?.RejectionReason;
                if (observedReason == null)
                {
                    return ReplayReport.Diverged(
                        terminal.Sequence,
                        "TerminalOutcome",
                        ReasonDiff("entries/" + terminal.RequestId.Value, "Rejected", "accepted")
                    );
                }

                if (!observedReason.Value.Equals(terminal.RejectionReason!.Value))
                {
                    return ReplayReport.Diverged(
                        terminal.Sequence,
                        "RejectionReason",
                        ReasonDiff(
                            "entries/" + terminal.RequestId.Value,
                            terminal.RejectionReason.Value.Value,
                            observedReason.Value.Value
                        )
                    );
                }

                // 効果ゼロの保証です。双子の側で許可は発行されていません。
                _capture.TryGet(terminal.RequestId, out var captured);
                if (captured?.Before != null)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "RejectedWithEffect", null);
                }

                var recorded = DecodeBlob(terminal.AfterView, default);
                return CompareStates(
                    terminal.Sequence,
                    "AfterState",
                    recorded,
                    terminal.AfterView,
                    MaterializeTwinView()
                );
            }

            private ReplayReport? CompareCommitments(
                TerminalCut terminal,
                TerminalEvidence observed
            )
            {
                if (observed.Commitments.Count != terminal.Continuations.Count)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "Commitments", null);
                }

                for (var index = 0; index < terminal.Continuations.Count; index++)
                {
                    if (!observed.Commitments[index].Equals(terminal.Continuations[index]))
                    {
                        return ReplayReport.Diverged(terminal.Sequence, "Commitments", null);
                    }
                }

                return null;
            }

            private ReplayReport? ReevaluateWait(PredicateResolved resolved)
            {
                // ドライバーに届くのは Satisfied の解決だけです (残りは計画された
                // 停止です)。この位置で評価し直して、真になることを求めます。
                // 証人のバイト単位の一致ではありません (§5.6)。
                var definition = DefinitionFor(resolved.OperationId);
                var result = PredicateEvaluator.Evaluate(
                    definition,
                    new MaterializationLookup(MaterializeTwinView().Materialization),
                    PredicateStructuralBounds.Default
                );
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    // 再生で実行できない評価は、Incomparable(reason) をそのまま
                    // 答えます (guarantees.md §3.3)。
                    return ReplayReport.Incomparable(
                        resolved.Sequence,
                        IncomparableReason.FromUnevaluable(result.Outcome.Reason)
                    );
                }

                if (result.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    return ReplayReport.Diverged(resolved.Sequence, "WaitNotSatisfied", null);
                }

                return null;
            }

            private ReplayReport? ReevaluateAssertion(AssertionEvaluated assertion)
            {
                // 記録された Unevaluable は計画された停止です。Satisfied と False は
                // 再び現れないといけません (§5.10。ケースの判定ではなく、再生の忠実さです)。
                var definition = PredicateDefinitionFor(assertion.Predicate);
                var result = PredicateEvaluator.Evaluate(
                    definition,
                    new MaterializationLookup(MaterializeTwinView().Materialization),
                    PredicateStructuralBounds.Default
                );
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    // 再生で実行できない評価は、Incomparable(reason) と答えます
                    // (guarantees.md §5.10, §3.3)。
                    return ReplayReport.Incomparable(
                        assertion.Sequence,
                        IncomparableReason.FromUnevaluable(result.Outcome.Reason)
                    );
                }

                if (result.Outcome.Kind != assertion.Outcome.Kind)
                {
                    return ReplayReport.Diverged(
                        assertion.Sequence,
                        "AssertionOutcome",
                        ReasonDiff(
                            "assertions/" + assertion.Predicate.Id.Value,
                            assertion.Outcome.ToString(),
                            result.Outcome.ToString()
                        )
                    );
                }

                return null;
            }

            private PredicateDefinition DefinitionFor(OperationId operation)
            {
                // 武装されたカットが契約を指名します。許可リストに入った定義は、
                // 事前スキャンでダイジェストによりそれに固定されています。
                for (var index = 0; index < _plan.Reading.Cuts.Count; index++)
                {
                    if (
                        _plan.Reading.Cuts[index] is PredicateArmed armed
                        && armed.OperationId.Equals(operation)
                    )
                    {
                        return PredicateDefinitionFor(armed.Predicate);
                    }
                }

                throw new InvalidOperationException(
                    "A resolved wait without its armed cut survived the pre-scan."
                );
            }

            private PredicateDefinition PredicateDefinitionFor(PredicateContractRef reference)
            {
                for (var index = 0; index < _allowlist.Predicates.Count; index++)
                {
                    if (_allowlist.Predicates[index].Reference.Equals(reference))
                    {
                        return _allowlist.Predicates[index].Definition;
                    }
                }

                throw new InvalidOperationException(
                    "A predicate outside the allowlist survived the pre-scan."
                );
            }

            private ReplayReport? CompareStates(
                EvidenceSequence position,
                string site,
                ObservationMaterialization recorded,
                ContentId recordedId,
                RecordMaterialization twin
            )
            {
                if (_mode == ReplayMode.ExactArtifact)
                {
                    // このモードは、正規の一致だけで定義されます (§5.3)。id が
                    // 合わないことが判定です。型付きの比較器は、できるときに
                    // 合わない理由を説明するだけです。
                    if (recordedId.Equals(twin.Canonical.Id))
                    {
                        return null;
                    }

                    var explanation = _driver._comparator.CompareState(
                        recorded,
                        twin.Materialization,
                        _plan.Profile
                    );
                    return ReplayReport.Diverged(
                        position,
                        "CanonicalMismatch",
                        explanation.Outcome.Kind == ReplayComparisonKind.Diverged
                            ? explanation.Diff
                            : null
                    );
                }

                // StrictSemantic では、型付きの比較器が判定です。その適格性の
                // ゲート (完全性、必須の拡張) は、正規の id がたまたま一致しても
                // 動かないといけません。ここでハッシュの近道をしてしまうと、
                // Incomparable の答えを飛ばしてしまいます (§5.1 では、近道は
                // 最適化であって、違う意味論ではありません)。
                var typed = _driver._comparator.CompareState(
                    recorded,
                    twin.Materialization,
                    _plan.Profile
                );
                switch (typed.Outcome.Kind)
                {
                    case ReplayComparisonKind.Incomparable:
                        return ReplayReport.Incomparable(position, typed.Outcome.Reason);
                    case ReplayComparisonKind.Diverged:
                        return ReplayReport.Diverged(position, site, typed.Diff);
                    default:
                        return null;
                }
            }

            private ObservationMaterialization DecodeBlob(ContentId id, SourceRevision revision)
            {
                if (!_plan.Reading.TryGetBlob(id, out var payload))
                {
                    // 読む側はすべての参照を検証済みです。ここで blob が無いことは、
                    // 作りとして起こりません。
                    throw new InvalidOperationException(
                        "A referenced blob survived the pre-scan unresolved."
                    );
                }

                // 時間の脚は出所の情報で、比較の材料ではありません (ADR 0012)。
                // 記録されたインカーネーションとカットのウォーターマークは、
                // デコードの組を満たすためだけにあります。
                return _driver._codec.Decode(payload, _plan.Opened.Incarnation, revision);
            }

            private RecordMaterialization MaterializeTwinView()
            {
                // ドライバーは双子の唯一の消費者のスレッドです。ポンプの合間の
                // 読み取りは、ポンプが見ているのと同じ静かな状態を観測します。
                if (
                    !_runtime.RecordObservation.TryMaterializeView(
                        _plan.Profile.RecordView,
                        _plan.Profile.Scope,
                        null,
                        out var materialization,
                        out _
                    )
                )
                {
                    throw new InvalidOperationException(
                        "The twin's record view did not materialize."
                    );
                }

                return materialization!;
            }

            private bool HasTerminal(RequestId request) =>
                _capture.TryGet(MapId(request), out var captured) && captured.Terminal != null;

            private void PumpUntilAdmitted(Func<bool> condition)
            {
                // 受け入れは同期的なカーネルの作業です。上限のある素のターンを
                // 回せば、受け入れられるか、受け入れでは答えられない構造だったかが
                // 分かります。
                const int maxAdmissionSteps = 256;
                for (var step = 0; step < maxAdmissionSteps; step++)
                {
                    if (condition())
                    {
                        return;
                    }

                    _environment.AdvanceAdmissionOnly();
                }

                if (!condition())
                {
                    throw new InvalidOperationException(
                        "The twin stalled: the admission never completed."
                    );
                }
            }

            private void PumpUntil(Func<bool> condition)
            {
                // 環境の手順を1つずつ進めます。条件がすべての手順をゲートするので、
                // ドライバーがまだ比べていない境界を双子が越えて走ることは
                // ありません (受け入れだけの項目が、ポンプ粒度の世界で自分の効果に
                // 届いてはいけません)。止まっている双子には、非同期の実行側が完了を
                // 報告するための、上限のある猶予を与えます。それを過ぎたら
                // 止まったものとして数えます。
                const int maxStepsPerWait = 65536;
                var idleGrace = 256;
                for (var step = 0; step < maxStepsPerWait; step++)
                {
                    if (condition())
                    {
                        return;
                    }

                    if (!_environment.Advance() && !condition())
                    {
                        if (--idleGrace <= 0)
                        {
                            throw new InvalidOperationException(
                                "The twin stalled: the expected evidence never arrived."
                            );
                        }

                        System.Threading.Thread.Sleep(1);
                    }
                }

                if (!condition())
                {
                    throw new InvalidOperationException(
                        "The twin stalled: the expected evidence never arrived."
                    );
                }
            }

            private static SemanticDiff ReasonDiff(string path, string recorded, string actual) =>
                new SemanticDiff(
                    ValueArray<SemanticDiffEntry>.From(
                        new[] { new SemanticDiffEntry(path, "ValueMismatch", recorded, actual) }
                    )
                );

            private sealed class SubmissionProbe : ISubmissionObserver
            {
                internal bool Answered { get; private set; }

                internal RejectionReason? RejectionReason { get; private set; }

                public void OnAccepted(RequestId request) => Answered = true;

                public void OnRejected(RequestId request, RejectionReason reason)
                {
                    Answered = true;
                    RejectionReason = reason;
                }
            }
        }
    }
}
