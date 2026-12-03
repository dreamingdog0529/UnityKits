using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Internal;
using UnityKits.SignalRouter.Recording;

namespace UnityKits.SignalRouter.Replay
{
    public enum ReplayVerdict
    {
        Match,
        Mismatch,
        CorruptedRecording,
        IncompleteRecording,
        IncompatibleFormat,
    }

    public enum ReplayMismatchKind
    {
        SideEffectRequestMismatch,
        OperationOutcomeMismatch,
        StateSnapshotMismatch,
        PredicateEvaluationMismatch,
        EntryCountMismatch,
    }

    public sealed class FieldDiff
    {
        public FieldDiff(string fieldPath, string expected, string actual)
        {
            FieldPath = fieldPath;
            Expected = expected;
            Actual = actual;
        }

        public string FieldPath { get; }

        public string Expected { get; }

        public string Actual { get; }
    }

    public sealed class ReplayMismatch
    {
        internal ReplayMismatch(long entrySequence, long tick, OperationId? operationId, ReplayMismatchKind kind, ContentHash? expectedHash, ContentHash? actualHash, string expectedSummary, string actualSummary, IReadOnlyList<FieldDiff>? fieldDiffs)
        {
            EntrySequence = entrySequence;
            Tick = tick;
            OperationId = operationId;
            Kind = kind;
            ExpectedHash = expectedHash;
            ActualHash = actualHash;
            ExpectedSummary = expectedSummary;
            ActualSummary = actualSummary;
            FieldDiffs = fieldDiffs ?? Array.Empty<FieldDiff>();
        }

        public long EntrySequence { get; }

        public long Tick { get; }

        public OperationId? OperationId { get; }

        public ReplayMismatchKind Kind { get; }

        public ContentHash? ExpectedHash { get; }

        public ContentHash? ActualHash { get; }

        public string ExpectedSummary { get; }

        public string ActualSummary { get; }

        public IReadOnlyList<FieldDiff> FieldDiffs { get; }
    }

    public sealed class ReplayResult
    {
        internal ReplayResult(ReplayVerdict verdict, long comparedEntries, ReplayMismatch? firstMismatch, ObservationCoverage? coverage, ContentHash? recordingHash)
        {
            Verdict = verdict;
            ComparedEntries = comparedEntries;
            FirstMismatch = firstMismatch;
            Coverage = coverage ?? ObservationCoverage.Empty;
            RecordingHash = recordingHash;
        }

        public ReplayVerdict Verdict { get; }

        public bool IsMatch => Verdict == ReplayVerdict.Match;

        public long ComparedEntries { get; }

        public ReplayMismatch? FirstMismatch { get; }

        public ObservationCoverage Coverage { get; }

        public ContentHash? RecordingHash { get; }
    }

    public interface IReplayComparer
    {
        ReplayMismatch? Compare(EvidenceEntry expected, EvidenceEntry actual);
    }

    public sealed class ReplayOptions
    {
        public bool AllowIncompleteRecording { get; set; }

        public IReadOnlyCollection<string>? IgnoredStateFields { get; set; }

        public IReplayComparer? CustomComparer { get; set; }
    }

    public static class EvidenceReader
    {
        public static RecordingSummary ReadSummary(string filePath)
        {
            if (filePath == null)
                throw new ArgumentNullException(nameof(filePath));
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return ReadSummary(stream);
            }
        }

        public static RecordingSummary ReadSummary(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            var data = RecordingFormat.Read(stream);
            if (data._formatVersion != RecordingFormat.CurrentFormatVersion)
            {
                throw new EvidenceFormatException("Recording format version " + data._formatVersion + " is not supported; this build reads format version " + RecordingFormat.CurrentFormatVersion + " only.");
            }

            if (data._hashError != null)
                throw new EvidenceFormatException(data._hashError);
            var gaps = new List<CoverageGap>();
            foreach (var entry in data._entries)
            {
                if (entry.Kind == EvidenceEntryKind.CoverageGap)
                {
                    gaps.Add(new CoverageGap(CoverageGapKind.StartedMidSession, entry.Detail ?? "A coverage gap was recorded."));
                }
            }

            if (!data._isComplete)
                gaps.Add(new CoverageGap(CoverageGapKind.Truncated, "The recording has no complete footer."));
            return new RecordingSummary(data._entries.Count, data._isComplete, data._contentHash, new ObservationCoverage(gaps), data._applicationName);
        }
    }

    public sealed class ReplayRunner
    {
        private readonly ReplayOptions _options;

        public ReplayRunner(ReplayOptions? options = null)
        {
            _options = options ?? new ReplayOptions();
        }

        public static ReplayResult Replay(string filePath, Action<SignalKernelBuilder> configure, ReplayOptions? options = null)
        {
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            var runner = new ReplayRunner(options);
            return runner.Run(filePath, () =>
            {
                var builder = SignalKernel.CreateBuilder();
                configure(builder);
                return builder.Build();
            });
        }

        public ReplayResult Run(string filePath, Func<SignalKernel> createKernel)
        {
            if (filePath == null)
                throw new ArgumentNullException(nameof(filePath));
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return Run(stream, createKernel);
            }
        }

        public ReplayResult Run(Stream recordingStream, Func<SignalKernel> createKernel)
        {
            if (recordingStream == null)
                throw new ArgumentNullException(nameof(recordingStream));
            if (createKernel == null)
                throw new ArgumentNullException(nameof(createKernel));
            RecordingData data;
            try
            {
                data = RecordingFormat.Read(recordingStream);
            }
            catch (Exception exception) when (exception is FormatException || exception is InvalidOperationException || exception is OverflowException)
            {
                return new ReplayResult(ReplayVerdict.CorruptedRecording, 0, null, null, null);
            }

            if (data._formatVersion != RecordingFormat.CurrentFormatVersion)
            {
                return new ReplayResult(ReplayVerdict.IncompatibleFormat, 0, null, null, null);
            }

            if (data._hashError != null)
            {
                return new ReplayResult(ReplayVerdict.CorruptedRecording, 0, null, null, null);
            }

            var gaps = new List<CoverageGap>();
            foreach (var entry in data._entries)
            {
                if (entry.Kind == EvidenceEntryKind.CoverageGap)
                    gaps.Add(new CoverageGap(CoverageGapKind.StartedMidSession, entry.Detail ?? "A coverage gap was recorded."));
            }

            var coverage = new ObservationCoverage(gaps);
            if (!data._isComplete && !_options.AllowIncompleteRecording)
            {
                return new ReplayResult(ReplayVerdict.IncompleteRecording, 0, null, coverage, data._contentHash);
            }

            var actualToRecorded = new Dictionary<long, long>();
            var recorded = new RecordedSideEffectExecutor(data._entries, actualToRecorded);
            using (var kernel = createKernel())
            {
                if (kernel == null)
                    throw new InvalidOperationException("The kernel factory returned null.");
                var actual = new List<EvidenceEntry>();
                using (kernel.Subscribe(new Collector(actual)))
                {
                    kernel.Start(recorded);
                    Drive(kernel, data._entries, actualToRecorded);
                    kernel.Stop();
                }

                return Compare(data, actual, coverage);
            }
        }

        private static void Drive(SignalKernel kernel, IReadOnlyList<EvidenceEntry> entries, Dictionary<long, long> actualToRecorded)
        {
            foreach (var entry in entries)
            {
                if (entry.Kind == EvidenceEntryKind.OperationSubmitted)
                {
                    var id = kernel.Submit(entry.NodeId!, entry.Capability!, entry.Values);
                    if (entry.OperationId.HasValue)
                        actualToRecorded[id.Value] = entry.OperationId.Value.Value;
                    for (var i = 0; i < 100 && kernel.GetOperation(id) == null; i++)
                        kernel.Tick();
                }
                else if (entry.Kind == EvidenceEntryKind.StatePublished)
                {
                    try
                    {
                        kernel.State.Publish(entry.DocumentId!, entry.Values);
                    }
                    catch (ArgumentException) { }
                    catch (KeyNotFoundException) { }
                }
            }
        }

        private ReplayResult Compare(RecordingData data, List<EvidenceEntry> actualAll, ObservationCoverage coverage)
        {
            var expected = FilterComparable(data._entries);
            var actual = FilterComparable(actualAll);
            var operationIds = new Dictionary<long, long>();
            var compared = 0L;
            var count = Math.Min(expected.Count, actual.Count);
            for (var i = 0; i < count; i++)
            {
                var mismatch = ComparePair(expected[i], actual[i], operationIds);
                if (mismatch != null)
                    return new ReplayResult(ReplayVerdict.Mismatch, compared, mismatch, coverage, data._contentHash);
                compared++;
            }

            if (expected.Count != actual.Count)
            {
                var at = count < expected.Count ? expected[count] : null;
                var mismatch = new ReplayMismatch(at != null ? at.Sequence : 0, at != null ? at.Tick : 0, at != null ? at.OperationId : null, ReplayMismatchKind.EntryCountMismatch, null, null, "expected " + expected.Count + " comparable entries", "actual " + actual.Count + " comparable entries", null);
                return new ReplayResult(ReplayVerdict.Mismatch, compared, mismatch, coverage, data._contentHash);
            }

            return new ReplayResult(ReplayVerdict.Match, compared, null, coverage, data._contentHash);
        }

        private static List<EvidenceEntry> FilterComparable(IEnumerable<EvidenceEntry> entries)
        {
            var list = new List<EvidenceEntry>();
            foreach (var entry in entries)
            {
                if (entry.Kind == EvidenceEntryKind.TopologyChanged || entry.Kind == EvidenceEntryKind.CoverageGap)
                    continue;
                list.Add(entry);
            }

            return list;
        }

        private ReplayMismatch? ComparePair(EvidenceEntry expected, EvidenceEntry actual, Dictionary<long, long> operationIds)
        {
            if (_options.CustomComparer != null)
                return _options.CustomComparer.Compare(expected, actual);
            var diffs = new List<FieldDiff>();
            if (expected.Kind != actual.Kind)
                diffs.Add(new FieldDiff("kind", expected.Kind.ToString(), actual.Kind.ToString()));
            if (!OperationIdsMatch(expected, actual, operationIds))
                diffs.Add(new FieldDiff("operationId", Text(expected.OperationId), Text(actual.OperationId)));
            if (!string.Equals(expected.NodeId, actual.NodeId, StringComparison.Ordinal))
                diffs.Add(new FieldDiff("nodeId", expected.NodeId ?? "null", actual.NodeId ?? "null"));
            if (!string.Equals(expected.Capability, actual.Capability, StringComparison.Ordinal))
                diffs.Add(new FieldDiff("capability", expected.Capability ?? "null", actual.Capability ?? "null"));
            if (expected.Outcome != actual.Outcome)
                diffs.Add(new FieldDiff("outcome", Text(expected.Outcome), Text(actual.Outcome)));
            if (!string.Equals(expected.Reason, actual.Reason, StringComparison.Ordinal))
                diffs.Add(new FieldDiff("reason", expected.Reason ?? "null", actual.Reason ?? "null"));
            if (!string.Equals(expected.DocumentId, actual.DocumentId, StringComparison.Ordinal))
                diffs.Add(new FieldDiff("documentId", expected.DocumentId ?? "null", actual.DocumentId ?? "null"));
            CompareValues(expected, actual, diffs);
            var ignoreStateHash = _options.IgnoredStateFields != null && _options.IgnoredStateFields.Count > 0;
            if (!ignoreStateHash && expected.StateHash != actual.StateHash)
            {
                diffs.Add(new FieldDiff("stateHash", Text(expected.StateHash), Text(actual.StateHash)));
            }

            if (diffs.Count == 0)
                return null;
            return new ReplayMismatch(expected.Sequence, expected.Tick, expected.OperationId, KindOf(expected.Kind), expected.StateHash, actual.StateHash, Summarize(expected), Summarize(actual), diffs);
        }

        private static bool OperationIdsMatch(EvidenceEntry expected, EvidenceEntry actual, Dictionary<long, long> operationIds)
        {
            if (expected.OperationId == actual.OperationId)
                return true;
            if (!expected.OperationId.HasValue || !actual.OperationId.HasValue)
                return false;
            if (operationIds.TryGetValue(expected.OperationId.Value.Value, out var known))
                return known == actual.OperationId.Value.Value;
            if (expected.Kind != EvidenceEntryKind.OperationSubmitted)
                return false;
            operationIds[expected.OperationId.Value.Value] = actual.OperationId.Value.Value;
            return true;
        }

        private void CompareValues(EvidenceEntry expected, EvidenceEntry actual, List<FieldDiff> diffs)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var name in expected.Values.Keys)
            {
                if (!IsIgnored(name))
                    names.Add(name);
            }

            foreach (var name in actual.Values.Keys)
            {
                if (!IsIgnored(name))
                    names.Add(name);
            }

            foreach (var name in names)
            {
                var hasExpected = expected.Values.TryGetValue(name, out var expectedValue);
                var hasActual = actual.Values.TryGetValue(name, out var actualValue);
                if (!hasExpected || !hasActual || !expectedValue.Equals(actualValue))
                {
                    diffs.Add(new FieldDiff("values." + name, hasExpected ? expectedValue.ToString() : "missing", hasActual ? actualValue.ToString() : "missing"));
                }
            }
        }

        private bool IsIgnored(string field) => _options.IgnoredStateFields != null && Contains(_options.IgnoredStateFields, field);

        private static bool Contains(IReadOnlyCollection<string> values, string target)
        {
            foreach (var value in values)
            {
                if (string.Equals(value, target, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static ReplayMismatchKind KindOf(EvidenceEntryKind kind)
        {
            switch (kind)
            {
                case EvidenceEntryKind.OperationSubmitted:
                case EvidenceEntryKind.SideEffectCompleted:
                    return ReplayMismatchKind.SideEffectRequestMismatch;
                case EvidenceEntryKind.OperationCompleted:
                    return ReplayMismatchKind.OperationOutcomeMismatch;
                case EvidenceEntryKind.StatePublished:
                    return ReplayMismatchKind.StateSnapshotMismatch;
                default:
                    return ReplayMismatchKind.EntryCountMismatch;
            }
        }

        private static string Summarize(EvidenceEntry entry) => entry.Kind + " op=" + Text(entry.OperationId) + " node=" + (entry.NodeId ?? "-") + " capability=" + (entry.Capability ?? "-") + " outcome=" + Text(entry.Outcome);

        private static string Text(OperationId? value) => value.HasValue ? value.Value.ToString() : "null";

        private static string Text(OutcomeKind? value) => value.HasValue ? value.Value.ToString() : "null";

        private static string Text(ContentHash? value) => value.HasValue ? value.Value.ToString() : "null";

        private sealed class Collector : IKernelObserver
        {
            private readonly List<EvidenceEntry> _entries;

            internal Collector(List<EvidenceEntry> entries)
            {
                _entries = entries;
            }

            public void OnEntry(EvidenceEntry entry) => _entries.Add(entry);
        }

        private sealed class RecordedSideEffectExecutor : ISideEffectExecutor
        {
            private readonly Dictionary<long, EvidenceEntry> _completions = new Dictionary<long, EvidenceEntry>();
            private readonly Dictionary<long, long> _actualToRecorded;

            internal RecordedSideEffectExecutor(IEnumerable<EvidenceEntry> entries, Dictionary<long, long> actualToRecorded)
            {
                _actualToRecorded = actualToRecorded;
                foreach (var entry in entries)
                {
                    if (entry.Kind == EvidenceEntryKind.SideEffectCompleted && entry.OperationId.HasValue)
                    {
                        _completions[entry.OperationId.Value.Value] = entry;
                    }
                }
            }

            public ValueTask<SideEffectResult> ExecuteAsync(SideEffectRequest request, CancellationToken cancellationToken)
            {
                var key = request.OperationId.Value;
                if (_actualToRecorded.TryGetValue(key, out var recordedId))
                    key = recordedId;
                if (!_completions.TryGetValue(key, out var recorded))
                {
                    return new ValueTask<SideEffectResult>(SideEffectResult.NotCovered("No recorded side effect completion for operation " + request.OperationId + "."));
                }

                var reason = recorded.Reason ?? "Recorded outcome " + recorded.Outcome + ".";
                switch (recorded.Outcome)
                {
                    case OutcomeKind.Succeeded:
                        return new ValueTask<SideEffectResult>(SideEffectResult.Succeeded(recorded.Values));
                    case OutcomeKind.Failed:
                        return new ValueTask<SideEffectResult>(SideEffectResult.Failed(reason, recorded.Detail));
                    case OutcomeKind.Refused:
                        return new ValueTask<SideEffectResult>(SideEffectResult.Refused(reason));
                    case OutcomeKind.Rejected:
                        return new ValueTask<SideEffectResult>(SideEffectResult.Rejected(reason));
                    case OutcomeKind.NotCovered:
                        return new ValueTask<SideEffectResult>(SideEffectResult.NotCovered(reason));
                    default:
                        return new ValueTask<SideEffectResult>(SideEffectResult.NotCovered("Recorded outcome was missing."));
                }
            }
        }
    }
}
