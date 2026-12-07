using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    public enum SignalReplayStatus
    {
        Matched = 0,
        Mismatched = 1,
        Failed = 2,
    }

    public sealed class SignalReplayOptions
    {
        public SignalComparisonOptions? Comparison { get; private set; }

        public bool VerifyInitialSnapshot { get; private set; } = true;

        public bool VerifyIntermediateSnapshots { get; private set; } = true;

        public static SignalReplayOptions Create() => new SignalReplayOptions();

        public SignalReplayOptions WithComparison(SignalComparisonOptions? comparison)
        {
            Comparison = comparison;
            return this;
        }

        public SignalReplayOptions WithVerifyInitialSnapshot(bool verify)
        {
            VerifyInitialSnapshot = verify;
            return this;
        }

        public SignalReplayOptions WithVerifyIntermediateSnapshots(bool verify)
        {
            VerifyIntermediateSnapshots = verify;
            return this;
        }
    }

    public sealed class SignalReplayResult
    {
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
            RecordingId = recordingId ?? throw new ArgumentNullException(nameof(recordingId));
            Status = status;
            CompletedSteps = completedSteps;
            TotalSteps = totalSteps;
            FailedStepSequence = failedStepSequence;
            Differences = differences ?? Array.Empty<SignalDiffEntry>();
            Error = error;
        }

        public string RecordingId { get; }

        public SignalReplayStatus Status { get; }

        public bool IsMatch => Status == SignalReplayStatus.Matched;

        public int CompletedSteps { get; }

        public int TotalSteps { get; }

        public int? FailedStepSequence { get; }

        public IReadOnlyList<SignalDiffEntry> Differences { get; }

        public string? Error { get; }
    }

    public static class SignalReplayer
    {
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
