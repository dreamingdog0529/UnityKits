using System;
using System.Collections.Generic;
using SignalRouter.Codec.Recording;
using SignalRouter.Comparison;
using SignalRouter.Contracts;

namespace SignalRouter.Replay
{
    public static class ReplayPreScan
    {
        public static PreScanResult Scan(
            byte[] artifact,
            ArtifactReadLimits limits,
            ReplayAllowlist allowlist,
            ComparisonVocabulary vocabulary,
            ISecretReferenceResolver? secretResolver,
            ReplayTrustOptions trust
        )
        {
            if (artifact == null)
            {
                throw new ArgumentNullException(nameof(artifact));
            }

            if (limits == null)
            {
                throw new ArgumentNullException(nameof(limits));
            }

            if (allowlist == null)
            {
                throw new ArgumentNullException(nameof(allowlist));
            }

            if (vocabulary == null)
            {
                throw new ArgumentNullException(nameof(vocabulary));
            }

            if (trust == null)
            {
                throw new ArgumentNullException(nameof(trust));
            }

            // 出所は解析の前にもゲートになります。Trusted ちょうどでないものは、
            // 逆シリアル化された設定から来た未定義の enum 値も含めて、明示的に
            // オプトインされていない限り断られます (security-resources.md §6。
            // 閉じる側に倒します)。
            if (trust.Provenance != ArtifactProvenance.Trusted && !trust.AcceptUntrustedArtifacts)
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.UntrustedProvenance)
                );
            }

            ArtifactReadResult reading;
            try
            {
                reading = ArtifactReader.Read(artifact, limits);
            }
            catch (RecordingFormatException exception)
            {
                // 上限のあるリーダーは、予算を超えた入力や、末尾の破れのルールでは
                // 吸収できない壊れたフレーミングで例外を投げます。拒否を決めるのは
                // 安定したコードで、例外の内部ではありません。
                return PreScanResult.Refused(
                    new ReplayRefusal(
                        string.Equals(exception.Code, "OverBudget", StringComparison.Ordinal)
                            ? ReplayRefusalCodes.ResourceLimit
                            : ReplayRefusalCodes.ArtifactIntegrity
                    )
                );
            }

            if (reading.IntegrityFailure)
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                );
            }

            var classification = EvidenceSemantics.ClassifyArtifact(reading.Facts);
            if (classification.Outcome.Kind == RecordingOutcomeKind.OpenFailed)
            {
                // 再生の相手になるアーティファクトが存在しません (guarantees.md §3.2)。
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.OpenFailed));
            }

            if (reading.Profile == null)
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                );
            }

            // 読む側自身の判定も信頼の境界に加わります (§7 の「完全性」はバイト
            // だけではなく、閉包や構造も含みます)。ルール違反や、閉包の再計算の
            // 失敗があると、アーティファクトは入力になれません。正直な不完全さは
            // 計画できるままにします。閉じの欠けや、失敗の対応表が明示的に停止を
            // 計画している末尾欠けの形 (終わっていない連なり、解決されていない
            // アーム) は、改ざんではなく切り取られた事実だからです。
            for (var index = 0; index < classification.Violations.Count; index++)
            {
                if (!IsHonestIncompleteness(classification.Violations[index]))
                {
                    return PreScanResult.Refused(
                        new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                    );
                }
            }

            if (
                classification.Closure != ClosureCheckResult.Verified
                && classification.Closure != ClosureCheckResult.MissingClose
            )
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                );
            }

            var resolution = ProfileResolver.Resolve(
                reading.Profile,
                allowlist.SupportedProfile,
                vocabulary
            );
            if (!resolution.IsResolved)
            {
                return PreScanResult.Incomparable(resolution.IncomparableReason!.Value);
            }

            var opened = FindOpened(reading.Cuts);
            if (opened == null)
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                );
            }

            var allowlistRefusal = CheckAllowlist(opened, reading.Cuts, allowlist);
            if (allowlistRefusal != null)
            {
                return PreScanResult.Refused(allowlistRefusal);
            }

            var entries = BuildEntries(reading.Cuts, out var structural);
            if (structural)
            {
                return PreScanResult.Refused(
                    new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity)
                );
            }

            var stop = PlanStop(reading.Cuts, classification, entries, secretResolver);
            return PreScanResult.Planned(
                new ReplayPlan(
                    opened,
                    resolution.Effective!,
                    classification,
                    entries,
                    stop,
                    reading
                )
            );
        }

        private static bool IsHonestIncompleteness(RuleViolation violation) =>
            string.Equals(
                violation.Description,
                "Permitted interaction without terminal",
                StringComparison.Ordinal
            )
            || string.Equals(
                violation.Description,
                "Admitted interaction without terminal",
                StringComparison.Ordinal
            )
            || string.Equals(
                violation.Description,
                "PredicateArmed without a matching PredicateResolved",
                StringComparison.Ordinal
            );

        private static RecordingOpened? FindOpened(ValueArray<EvidenceCut> cuts)
        {
            for (var index = 0; index < cuts.Count; index++)
            {
                if (cuts[index] is RecordingOpened opened)
                {
                    return opened;
                }
            }

            return null;
        }

        private static ReplayRefusal? CheckAllowlist(
            RecordingOpened opened,
            ValueArray<EvidenceCut> cuts,
            ReplayAllowlist allowlist
        )
        {
            // E1 で固定された表は、対象の実行環境で再現できないといけません。
            // 双子のブートストラップが等しいことが、あとのすべての実体化の比較の
            // 前提だからです。参照されている部分集合だけではなく、カタログ全体を
            // 確かめます。
            for (var index = 0; index < opened.CompletionBindings.Count; index++)
            {
                if (!ContainsBinding(allowlist.Capabilities, opened.CompletionBindings[index]))
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            for (var index = 0; index < opened.StateSourceContracts.Count; index++)
            {
                if (!ContainsSource(allowlist.StateSources, opened.StateSourceContracts[index]))
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            for (var index = 0; index < opened.PredicateContracts.Count; index++)
            {
                if (FindPredicate(allowlist, opened.PredicateContracts[index]) == null)
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            // 登録された定義は、ダイジェストを通して E1 で固定されます
            // (ADR 0015)。武装された待ちと表明はどれも、許可リストに入った定義から
            // 記録されたオペランドのダイジェストを導き直せないといけません。
            // そうでなければ、対象の実行環境の契約は記録されたものとは別です。
            for (var index = 0; index < cuts.Count; index++)
            {
                switch (cuts[index])
                {
                    case PredicateArmed armed:
                    {
                        var entry = FindPredicate(allowlist, armed.Predicate);
                        if (entry == null)
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        if (
                            !PredicateCanonicalizer
                                .DigestOf(entry.Definition)
                                .Equals(armed.Operands)
                        )
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.PredicateDigestMismatch);
                        }

                        break;
                    }

                    case AssertionEvaluated assertion:
                    {
                        var entry = FindPredicate(allowlist, assertion.Predicate);
                        if (entry == null)
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        if (
                            !PredicateCanonicalizer
                                .DigestOf(entry.Definition)
                                .Equals(assertion.Operands)
                        )
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.PredicateDigestMismatch);
                        }

                        break;
                    }

                    case AdmissionCut admission:
                        if (
                            !ContainsCapability(
                                allowlist.Capabilities,
                                admission.Invocation.Contract
                            )
                        )
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        break;
                }
            }

            return null;
        }

        private static bool ContainsBinding(
            ValueArray<CompletionBinding> bindings,
            CompletionBinding candidate
        )
        {
            for (var index = 0; index < bindings.Count; index++)
            {
                if (bindings[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsCapability(
            ValueArray<CompletionBinding> bindings,
            CapabilityContractRef capability
        )
        {
            for (var index = 0; index < bindings.Count; index++)
            {
                if (bindings[index].Capability.Equals(capability))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsSource(
            ValueArray<StateSourceBinding> sources,
            StateSourceBinding candidate
        )
        {
            for (var index = 0; index < sources.Count; index++)
            {
                if (sources[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static PredicateAllowlistEntry? FindPredicate(
            ReplayAllowlist allowlist,
            PredicateContractRef reference
        )
        {
            for (var index = 0; index < allowlist.Predicates.Count; index++)
            {
                if (allowlist.Predicates[index].Reference.Equals(reference))
                {
                    return allowlist.Predicates[index];
                }
            }

            return null;
        }

        private static ValueArray<ReplayEntry> BuildEntries(
            ValueArray<EvidenceCut> cuts,
            out bool structuralViolation
        )
        {
            structuralViolation = false;
            var order = new List<RequestId>();
            var admissions = new Dictionary<RequestId, AdmissionCut>();
            var permits = new Dictionary<RequestId, EffectPermit>();
            var terminals = new Dictionary<RequestId, TerminalCut>();
            for (var index = 0; index < cuts.Count; index++)
            {
                switch (cuts[index])
                {
                    case AdmissionCut admission:
                        // 厳密な比較の範囲には AuthorKey が必要です
                        // (recording-replay.md §5.3)。キーのない記録された対象は、
                        // 再生のときに宛て直すことができません。
                        if (
                            admissions.ContainsKey(admission.RequestId)
                            || !admission.ResolvedTarget.HasAuthorKey
                        )
                        {
                            structuralViolation = true;
                            return ValueArray<ReplayEntry>.Empty;
                        }

                        order.Add(admission.RequestId);
                        admissions.Add(admission.RequestId, admission);
                        break;
                    case EffectPermit permit:
                        // 終端のあとに来る許可は、順序の違う連なりです
                        // (R1: 1つのやり取りの E2 → E3 → E4 はこの順です)。
                        if (
                            !admissions.ContainsKey(permit.RequestId)
                            || permits.ContainsKey(permit.RequestId)
                            || terminals.ContainsKey(permit.RequestId)
                        )
                        {
                            structuralViolation = true;
                            return ValueArray<ReplayEntry>.Empty;
                        }

                        permits.Add(permit.RequestId, permit);
                        break;
                    case TerminalCut terminal:
                        if (
                            !admissions.ContainsKey(terminal.RequestId)
                            || terminals.ContainsKey(terminal.RequestId)
                        )
                        {
                            structuralViolation = true;
                            return ValueArray<ReplayEntry>.Empty;
                        }

                        terminals.Add(terminal.RequestId, terminal);
                        break;
                }
            }

            var entries = new ReplayEntry[order.Count];
            for (var index = 0; index < order.Count; index++)
            {
                var request = order[index];
                var admission = admissions[request];
                permits.TryGetValue(request, out var permit);
                terminals.TryGetValue(request, out var terminal);

                // 許可つきの BeforeEffect キャンセルは自己矛盾です (許可こそが
                // 効果の境界です)。PreCancelled として扱ってしまうと、許可された
                // 効果が、合成された効果なしの経路を通ってしまいます。許可された
                // かどうかのフラグも、許可の有無と一致していないといけません (R1)。
                if (
                    terminal != null
                    && (
                        terminal.EffectPermitted != (permit != null)
                        || (
                            permit != null
                            && terminal.Cancellation != null
                            && terminal.Cancellation.Phase == CancellationPhase.BeforeEffect
                        )
                    )
                )
                {
                    structuralViolation = true;
                    return ValueArray<ReplayEntry>.Empty;
                }

                var kind = ClassifyEntry(permit, terminal, out var shapeViolation);
                if (shapeViolation)
                {
                    structuralViolation = true;
                    return ValueArray<ReplayEntry>.Empty;
                }

                entries[index] = new ReplayEntry(request, kind, admission, permit, terminal);
            }

            return ValueArray<ReplayEntry>.From(entries);
        }

        private static ReplayEntryKind ClassifyEntry(
            EffectPermit? permit,
            TerminalCut? terminal,
            out bool shapeViolation
        )
        {
            shapeViolation = false;
            if (terminal == null)
            {
                return permit == null
                    ? ReplayEntryKind.AdmittedOnly
                    : ReplayEntryKind.OutcomeUnknown;
            }

            if (permit != null)
            {
                return ReplayEntryKind.Completed;
            }

            if (
                terminal.Cancellation != null
                && terminal.Cancellation.Phase == CancellationPhase.BeforeEffect
            )
            {
                return ReplayEntryKind.PreCancelled;
            }

            if (terminal.Outcome == InteractionOutcome.Rejected)
            {
                return ReplayEntryKind.Rejected;
            }

            if (terminal.Outcome == InteractionOutcome.Faulted)
            {
                return ReplayEntryKind.PreEffectFault;
            }

            // 許可のない Succeeded (や、その他の効果のある) 終端は、§6.1 の形では
            // そもそもありません。
            shapeViolation = true;
            return ReplayEntryKind.Rejected;
        }

        private static PlannedStop? PlanStop(
            ValueArray<EvidenceCut> cuts,
            ArtifactClassification classification,
            ValueArray<ReplayEntry> entries,
            ISecretReferenceResolver? secretResolver
        )
        {
            var candidates = new List<PlannedStop>();

            // 共有された静的な危険のスキャンが、仕様で指名された停止の形の
            // 正本です。事前スキャンはそれを停止の計画へ翻訳するだけです。
            for (var index = 0; index < classification.ReplayHazards.Count; index++)
            {
                var hazard = classification.ReplayHazards[index];
                candidates.Add(new PlannedStop(hazard.Position, StopKindOf(hazard), hazard.Reason));
            }

            // 共有スキャンの持ち物ではない、再生固有の候補です。最初の汚染区間と
            // 同じか先の位置は、効果の窓が重なっていなくても比べられません
            // (guarantees.md §3.5 の「同じか先」)。境界はバリアのカットの
            // ストリーム上の位置ではなく、区間自身の記録された端点です。
            // 時間の述語もここに加わるはずですが (Incomparable(TemporalPredicate),
            // §5.6)、v2 の述語の文法では表せません。理由は予約されたままにし、
            // 検出はしません。
            var barrier = FirstBarrier(cuts);
            if (barrier != null)
            {
                var position = FirstComparedAtOrBeyond(cuts, barrier.FirstObservedCut);
                if (position != null)
                {
                    candidates.Add(
                        new PlannedStop(
                            position.Value,
                            ReplayStopKind.Contamination,
                            IncomparableReason.Contamination
                        )
                    );
                }
            }

            // 記録された Unevaluable の表明は、その位置で Incomparable(reason) を
            // そのまま答えます (guarantees.md §5.10, §3.3)。
            for (var index = 0; index < cuts.Count; index++)
            {
                if (
                    cuts[index] is AssertionEvaluated assertion
                    && assertion.Outcome.Kind == PredicateEvaluationKind.Unevaluable
                )
                {
                    candidates.Add(
                        new PlannedStop(
                            assertion.Sequence,
                            ReplayStopKind.RecordedUnevaluable,
                            IncomparableReason.FromUnevaluable(assertion.Outcome.Reason)
                        )
                    );
                }
            }

            // 効果の前の基盤の障害は、その項目の前で止まります。健全な再生環境では
            // その障害は再現されませんし、再送すると、許可されたことのない効果を
            // 行ってしまうおそれがあります。
            for (var index = 0; index < entries.Count; index++)
            {
                if (entries[index].Kind == ReplayEntryKind.PreEffectFault)
                {
                    candidates.Add(
                        new PlannedStop(
                            entries[index].Admission.Sequence,
                            ReplayStopKind.PreEffectFault,
                            incomparability: null
                        )
                    );
                }
            }

            // 解決できない秘密への参照は、影響する項目の前で止まります
            // (recording-replay.md §7)。
            for (var index = 0; index < entries.Count; index++)
            {
                var arguments = entries[index].Admission.Arguments.Fields;
                for (var field = 0; field < arguments.Count; field++)
                {
                    if (!arguments[field].IsSecret)
                    {
                        continue;
                    }

                    if (
                        secretResolver == null
                        || !secretResolver.CanResolve(arguments[field].Secret)
                    )
                    {
                        candidates.Add(
                            new PlannedStop(
                                entries[index].Admission.Sequence,
                                ReplayStopKind.SecretUnresolvable,
                                incomparability: null
                            )
                        );
                        break;
                    }
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            // いちばん早い位置が勝ちます。同点のときは種類の順序で決定的に決めます。
            var earliest = candidates[0];
            for (var index = 1; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                if (
                    candidate.Position < earliest.Position
                    || (
                        candidate.Position.Equals(earliest.Position)
                        && candidate.Kind < earliest.Kind
                    )
                )
                {
                    earliest = candidate;
                }
            }

            return earliest;
        }

        private static ReplayStopKind StopKindOf(StaticReplayHazard hazard) =>
            hazard.Kind switch
            {
                StaticReplayHazardKind.OutcomeUnknownShape => ReplayStopKind.OutcomeUnknown,
                StaticReplayHazardKind.ContaminatedEffect => ReplayStopKind.Contamination,
                StaticReplayHazardKind.DuringEffectCancellation =>
                    ReplayStopKind.CancellationTiming,
                StaticReplayHazardKind.CancelledAfterEffectTerminal =>
                    ReplayStopKind.CancellationTiming,
                StaticReplayHazardKind.PredicateResolutionNotSatisfied => hazard.Reason.HasValue
                && hazard.Reason.Value.Equals(IncomparableReason.PredicateFault)
                    ? ReplayStopKind.PredicateFault
                    : ReplayStopKind.WaitTiming,

                // 閉じる側に倒します。このスキャナーが知らない危険の種類を、
                // 静かに軽い停止へ格下げすることはできません。
                _ => throw new InvalidOperationException(
                    "Unknown static replay hazard kind: " + hazard.Kind
                ),
            };

        private static ExternalMutationBarrier? FirstBarrier(ValueArray<EvidenceCut> cuts)
        {
            for (var index = 0; index < cuts.Count; index++)
            {
                if (cuts[index] is ExternalMutationBarrier barrier)
                {
                    return barrier;
                }
            }

            return null;
        }

        private static EvidenceSequence? FirstComparedAtOrBeyond(
            ValueArray<EvidenceCut> cuts,
            EvidenceSequence boundary
        )
        {
            for (var index = 0; index < cuts.Count; index++)
            {
                if (cuts[index].Sequence < boundary)
                {
                    continue;
                }

                if (cuts[index].Kind == EvidenceCutKind.ExternalMutationBarrier)
                {
                    continue;
                }

                return cuts[index].Sequence;
            }

            return null;
        }
    }
}
