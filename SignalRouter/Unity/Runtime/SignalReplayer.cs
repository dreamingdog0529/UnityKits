using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// <see cref="SignalRecording"/> の再生の全体的な結果を示す。
    /// </summary>
    public enum SignalReplayStatus
    {
        /// <summary>検証された全ての結果と状態スナップショットが記録と一致した。</summary>
        Matched = 0,

        /// <summary>コマンドの結果または状態スナップショットが記録と異なった。</summary>
        Mismatched = 1,

        /// <summary>再生を実行できなかった。記録が見つからない場合などに該当する。</summary>
        Failed = 2,
    }

    /// <summary>
    /// <see cref="SignalReplayer"/> の検証オプションを構成する。
    /// </summary>
    public sealed class SignalReplayOptions
    {
        /// <summary>省略可能なスナップショット比較オプションを取得する。</summary>
        public SignalComparisonOptions? Comparison { get; private set; }

        /// <summary>ステップを再生する前に初期ホストスナップショットを検証するかどうかを示す値を取得する。</summary>
        public bool VerifyInitialSnapshot { get; private set; } = true;

        /// <summary>各ステップの後に中間スナップショットを検証するかどうかを示す値を取得する。</summary>
        public bool VerifyIntermediateSnapshots { get; private set; } = true;

        /// <summary>既定の設定で <see cref="SignalReplayOptions"/> の新しいインスタンスを作成する。</summary>
        public static SignalReplayOptions Create() => new SignalReplayOptions();

        /// <summary>スナップショット検証時に使う <see cref="SignalComparisonOptions"/> を設定する。</summary>
        public SignalReplayOptions WithComparison(SignalComparisonOptions? comparison)
        {
            Comparison = comparison;
            return this;
        }

        /// <summary>ステップを実行する前に初期スナップショットを検証するかどうかを設定する。</summary>
        public SignalReplayOptions WithVerifyInitialSnapshot(bool verify)
        {
            VerifyInitialSnapshot = verify;
            return this;
        }

        /// <summary>再生された各ステップの後にスナップショットを検証するかどうかを設定する。</summary>
        public SignalReplayOptions WithVerifyIntermediateSnapshots(bool verify)
        {
            VerifyIntermediateSnapshots = verify;
            return this;
        }
    }

    /// <summary>
    /// <see cref="SignalRecording"/> の再生の結果を表す。
    /// </summary>
    public sealed class SignalReplayResult
    {
        /// <summary><see cref="SignalReplayResult"/> の新しいインスタンスを初期化する。</summary>
        public SignalReplayResult(
            string recordingId,
            SignalReplayStatus status,
            int completedSteps,
            int totalSteps,
            int? failedStepSequence = null,
            IReadOnlyList<SignalDiffEntry>? differences = null,
            string? error = null
        )
        {
            if (string.IsNullOrWhiteSpace(recordingId))
            {
                throw new ArgumentException("Recording id must not be empty.", nameof(recordingId));
            }

            RecordingId = recordingId;
            Status = status;
            CompletedSteps = completedSteps;
            TotalSteps = totalSteps;
            FailedStepSequence = failedStepSequence;
            if (differences is null || differences.Count == 0)
            {
                Differences = Array.Empty<SignalDiffEntry>();
            }
            else
            {
                var copy = new List<SignalDiffEntry>(differences.Count);
                for (var i = 0; i < differences.Count; i++)
                {
                    var entry = differences[i];
                    if (entry is null)
                    {
                        throw new ArgumentException("Differences must not contain null entries.", nameof(differences));
                    }

                    copy.Add(entry);
                }

                Differences = copy.AsReadOnly();
            }

            Error = error;
        }

        /// <summary>再生された記録の識別子を取得する。</summary>
        public string RecordingId { get; }

        /// <summary>再生の状態を取得する。</summary>
        public SignalReplayStatus Status { get; }

        /// <summary><see cref="Status"/> が <see cref="SignalReplayStatus.Matched"/> かどうかを示す値を取得する。</summary>
        public bool IsMatch => Status == SignalReplayStatus.Matched;

        /// <summary>再生が終了または分岐するまでに完了したステップ数を取得する。</summary>
        public int CompletedSteps { get; }

        /// <summary>記録内のステップの総数を取得する。</summary>
        public int TotalSteps { get; }

        /// <summary>失敗または分岐したステップの連番を、該当する場合に取得する。</summary>
        public int? FailedStepSequence { get; }

        /// <summary>検出された差異の読み取り専用リストを取得する。</summary>
        public IReadOnlyList<SignalDiffEntry> Differences { get; }

        /// <summary>省略可能なエラーの説明を取得する。</summary>
        public string? Error { get; }
    }

    /// <summary>
    /// 新しい <see cref="SignalHost"/> に対して <see cref="SignalRecording"/> セッションを再生し、決定性を検証する。
    /// </summary>
    public static class SignalReplayer
    {
        /// <summary><paramref name="hostFactory"/> が作成したホストに対して、指定した <paramref name="recording"/> を再生する。</summary>
        public static async Task<SignalReplayResult> ReplayAsync(
            SignalRecording recording,
            Func<SignalHost> hostFactory,
            SignalReplayOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            if (recording is null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            if (hostFactory is null)
            {
                throw new ArgumentNullException(nameof(hostFactory));
            }

            var effective = options ?? SignalReplayOptions.Create();
            using var host = hostFactory() ?? throw new InvalidOperationException("Host factory returned null.");

            if (effective.VerifyInitialSnapshot)
            {
                var actualInitial = host.CaptureSnapshot();
                var initialComparison = SignalStateComparer.Compare(
                    recording.InitialSnapshot,
                    actualInitial,
                    effective.Comparison
                );
                if (!initialComparison.IsEqual)
                {
                    return new SignalReplayResult(
                        recording.Id,
                        SignalReplayStatus.Mismatched,
                        0,
                        recording.Steps.Count,
                        failedStepSequence: 0,
                        differences: initialComparison.Differences,
                        error: "Initial state snapshot did not match recording."
                    );
                }
            }

            for (var i = 0; i < recording.Steps.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var step = recording.Steps[i];
                var handle = host.Enqueue(step.Command, cancellationToken);
                host.ProcessPending();
                var actualResult = await handle.Completion.ConfigureAwait(false);

                if (
                    actualResult.Status != step.Result.Status
                    || !string.Equals(actualResult.ErrorCode, step.Result.ErrorCode, StringComparison.Ordinal)
                )
                {
                    var diff = new[]
                    {
                        new SignalDiffEntry(
                            "steps[" + step.Sequence + "].status",
                            SignalDiffKind.Changed,
                            FormatOutcome(step.Result.Status, step.Result.ErrorCode),
                            FormatOutcome(actualResult.Status, actualResult.ErrorCode)
                        ),
                    };
                    return new SignalReplayResult(
                        recording.Id,
                        SignalReplayStatus.Mismatched,
                        i,
                        recording.Steps.Count,
                        failedStepSequence: step.Sequence,
                        differences: diff,
                        error: "Command outcome diverged at step " + step.Sequence + "."
                    );
                }

                if (effective.VerifyIntermediateSnapshots)
                {
                    var actualAfter = host.CaptureSnapshot();
                    var stepComparison = SignalStateComparer.Compare(
                        step.AfterSnapshot,
                        actualAfter,
                        effective.Comparison
                    );
                    if (!stepComparison.IsEqual)
                    {
                        return new SignalReplayResult(
                            recording.Id,
                            SignalReplayStatus.Mismatched,
                            i + 1,
                            recording.Steps.Count,
                            failedStepSequence: step.Sequence,
                            differences: stepComparison.Differences,
                            error: "State snapshot diverged after step " + step.Sequence + "."
                        );
                    }
                }
            }

            var actualFinal = host.CaptureSnapshot();
            var finalComparison = SignalStateComparer.Compare(
                recording.FinalSnapshot,
                actualFinal,
                effective.Comparison
            );
            if (!finalComparison.IsEqual)
            {
                return new SignalReplayResult(
                    recording.Id,
                    SignalReplayStatus.Mismatched,
                    recording.Steps.Count,
                    recording.Steps.Count,
                    failedStepSequence: recording.Steps.Count,
                    differences: finalComparison.Differences,
                    error: "Final state snapshot did not match recording."
                );
            }

            return new SignalReplayResult(
                recording.Id,
                SignalReplayStatus.Matched,
                recording.Steps.Count,
                recording.Steps.Count
            );
        }

        /// <summary><paramref name="store"/> から <paramref name="recordingId"/> で記録を読み込み、再生する。</summary>
        public static Task<SignalReplayResult> ReplayAsync(
            ISignalRecordingStore store,
            string recordingId,
            Func<SignalHost> hostFactory,
            SignalReplayOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            if (store is null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            if (string.IsNullOrWhiteSpace(recordingId))
            {
                throw new ArgumentException("Recording id must not be empty.", nameof(recordingId));
            }

            if (!store.TryLoad(recordingId, out var recording) || recording is null)
            {
                return Task.FromResult(
                    new SignalReplayResult(
                        recordingId,
                        SignalReplayStatus.Failed,
                        0,
                        0,
                        error: "Recording not found: " + recordingId
                    )
                );
            }

            return ReplayAsync(recording, hostFactory, options, cancellationToken);
        }

        private static string FormatOutcome(SignalStatus status, string? errorCode) =>
            string.IsNullOrEmpty(errorCode) ? status.ToString() : status + ":" + errorCode;
    }
}
