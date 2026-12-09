using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    public sealed class SignalReplayOptions
    {
        public bool StopOnFailure { get; set; }

        public bool CompareFinalSnapshot { get; set; } = true;
    }

    public sealed class SignalReplayStepResult
    {
        public SignalReplayStepResult(int index, SignalRecordingStep recordedStep, SignalCommandResult actualResult)
        {
            Index = index;
            RecordedStep = recordedStep ?? throw new ArgumentNullException(nameof(recordedStep));
            ActualResult = actualResult ?? throw new ArgumentNullException(nameof(actualResult));
        }

        public int Index { get; }

        public SignalRecordingStep RecordedStep { get; }

        public SignalCommandResult ActualResult { get; }

        public bool StatusMatches => RecordedStep.Result.Status == ActualResult.Status;
    }

    public sealed class SignalReplayResult
    {
        public SignalReplayResult(
            string recordingId,
            IReadOnlyList<SignalReplayStepResult> steps,
            SignalStateSnapshot finalSnapshot,
            SignalStateComparisonResult? comparison
        )
        {
            RecordingId = recordingId;
            Steps = steps;
            FinalSnapshot = finalSnapshot;
            Comparison = comparison;
        }

        public string RecordingId { get; }

        public IReadOnlyList<SignalReplayStepResult> Steps { get; }

        public SignalStateSnapshot FinalSnapshot { get; }

        public SignalStateComparisonResult? Comparison { get; }

        public bool IsSuccess
        {
            get
            {
                for (var i = 0; i < Steps.Count; i++)
                {
                    if (!Steps[i].StatusMatches)
                    {
                        return false;
                    }
                }

                return Comparison is null || Comparison.IsMatch;
            }
        }
    }

    public static class SignalReplayer
    {
        public static async Task<SignalReplayResult> ReplayAsync(
            SignalHost targetHost,
            SignalRecording recording,
            SignalReplayOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            if (targetHost is null)
            {
                throw new ArgumentNullException(nameof(targetHost));
            }

            if (recording is null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            var opts = options ?? new SignalReplayOptions();
            var stepResults = new List<SignalReplayStepResult>(recording.Steps.Count);

            for (var i = 0; i < recording.Steps.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var recorded = recording.Steps[i];
                var handle = targetHost.Enqueue(recorded.Command, cancellationToken);
                if (!targetHost.ImmediateExecution)
                {
                    targetHost.ProcessPending();
                }

                var actual = await handle.Completion.ConfigureAwait(false);
                var stepResult = new SignalReplayStepResult(i, recorded, actual);
                stepResults.Add(stepResult);

                if (opts.StopOnFailure && !stepResult.StatusMatches)
                {
                    break;
                }
            }

            var finalSnapshot = targetHost.CaptureSnapshot();
            var comparison = opts.CompareFinalSnapshot
                ? SignalStateComparer.Compare(recording.FinalSnapshot, finalSnapshot)
                : null;

            return new SignalReplayResult(recording.Id, stepResults.AsReadOnly(), finalSnapshot, comparison);
        }
    }
}
