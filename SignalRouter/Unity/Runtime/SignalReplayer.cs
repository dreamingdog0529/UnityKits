using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Indicates the overall outcome of replaying a <see cref="SignalRecording"/>.
    /// </summary>
    public enum SignalReplayStatus
    {
        /// <summary>All verified outcomes and state snapshots matched the recording.</summary>
        Matched = 0,

        /// <summary>A command outcome or state snapshot diverged from the recording.</summary>
        Mismatched = 1,

        /// <summary>Replay could not be executed (for example, the recording was not found).</summary>
        Failed = 2,
    }

    /// <summary>
    /// Configures verification options for <see cref="SignalReplayer"/>.
    /// </summary>
    public sealed class SignalReplayOptions
    {
        /// <summary>Gets the optional snapshot comparison options.</summary>
        public SignalComparisonOptions? Comparison { get; private set; }

        /// <summary>Gets a value indicating whether the initial host snapshot is verified before replaying steps.</summary>
        public bool VerifyInitialSnapshot { get; private set; } = true;

        /// <summary>Gets a value indicating whether intermediate snapshots are verified after each step.</summary>
        public bool VerifyIntermediateSnapshots { get; private set; } = true;

        /// <summary>Creates a new <see cref="SignalReplayOptions"/> instance with default settings.</summary>
        public static SignalReplayOptions Create() => new SignalReplayOptions();

        /// <summary>Sets the <see cref="SignalComparisonOptions"/> used during snapshot verification.</summary>
        public SignalReplayOptions WithComparison(SignalComparisonOptions? comparison)
        {
            Comparison = comparison;
            return this;
        }

        /// <summary>Sets whether to verify the initial snapshot before executing steps.</summary>
        public SignalReplayOptions WithVerifyInitialSnapshot(bool verify)
        {
            VerifyInitialSnapshot = verify;
            return this;
        }

        /// <summary>Sets whether to verify snapshots after each replayed step.</summary>
        public SignalReplayOptions WithVerifyIntermediateSnapshots(bool verify)
        {
            VerifyIntermediateSnapshots = verify;
            return this;
        }
    }

    /// <summary>
    /// Represents the outcome of replaying a <see cref="SignalRecording"/>.
    /// </summary>
    public sealed class SignalReplayResult
    {
        /// <summary>Initializes a new <see cref="SignalReplayResult"/>.</summary>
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

        /// <summary>Gets the identifier of the replayed recording.</summary>
        public string RecordingId { get; }

        /// <summary>Gets the replay status.</summary>
        public SignalReplayStatus Status { get; }

        /// <summary>Gets a value indicating whether <see cref="Status"/> is <see cref="SignalReplayStatus.Matched"/>.</summary>
        public bool IsMatch => Status == SignalReplayStatus.Matched;

        /// <summary>Gets the number of steps completed before replay finished or diverged.</summary>
        public int CompletedSteps { get; }

        /// <summary>Gets the total number of steps in the recording.</summary>
        public int TotalSteps { get; }

        /// <summary>Gets the sequence number of the step that failed or diverged, if applicable.</summary>
        public int? FailedStepSequence { get; }

        /// <summary>Gets the read-only list of detected differences.</summary>
        public IReadOnlyList<SignalDiffEntry> Differences { get; }

        /// <summary>Gets the optional error description.</summary>
        public string? Error { get; }
    }

    /// <summary>
    /// Replays <see cref="SignalRecording"/> sessions against a fresh <see cref="SignalHost"/> and verifies determinism.
    /// </summary>
    public static class SignalReplayer
    {
        /// <summary>Replays the specified <paramref name="recording"/> against a host created by <paramref name="hostFactory"/>.</summary>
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

        /// <summary>Loads a recording by <paramref name="recordingId"/> from <paramref name="store"/> and replays it.</summary>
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
