using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityKits.SignalRouter.Internal;

namespace UnityKits.SignalRouter.Recording
{
    public sealed class EvidenceFormatException : FormatException
    {
        public EvidenceFormatException(string message)
            : base(message) { }
    }

    public enum CoverageGapKind
    {
        StartedMidSession,
        StateSourceUnavailable,
        Truncated,
    }

    public sealed class CoverageGap
    {
        public CoverageGap(CoverageGapKind kind, string reason)
        {
            Kind = kind;
            Reason = ReasonGuard.Required(reason, nameof(reason));
        }

        public CoverageGapKind Kind { get; }

        public string Reason { get; }
    }

    public sealed class ObservationCoverage
    {
        internal ObservationCoverage(IReadOnlyList<CoverageGap>? gaps)
        {
            Gaps = gaps ?? Array.Empty<CoverageGap>();
        }

        public IReadOnlyList<CoverageGap> Gaps { get; }

        public bool HasGaps => Gaps.Count > 0;

        internal static ObservationCoverage Empty { get; } = new ObservationCoverage(null);
    }

    public sealed class RecordingOptions
    {
        public IReadOnlyCollection<string>? RedactedFields { get; set; }

        public byte[]? RedactionSalt { get; set; }

        public Func<DateTimeOffset>? DiagnosticTimestampProvider { get; set; }

        public bool FlushPerEntry { get; set; }
    }

    public sealed class RecordingSummary
    {
        internal RecordingSummary(long entryCount, bool isComplete, ContentHash? contentHash, ObservationCoverage? coverage, string? applicationName)
        {
            EntryCount = entryCount;
            IsComplete = isComplete;
            ContentHash = contentHash;
            Coverage = coverage ?? ObservationCoverage.Empty;
            ApplicationName = applicationName;
        }

        public long EntryCount { get; }

        public bool IsComplete { get; }

        public ContentHash? ContentHash { get; }

        public ObservationCoverage Coverage { get; }

        public string? ApplicationName { get; }
    }

    public static class EvidenceRecorder
    {
        public static RecordingSession Start(SignalKernel kernel, string filePath, RecordingOptions? options = null)
        {
            if (filePath == null)
                throw new ArgumentNullException(nameof(filePath));
            var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            return new RecordingSession(kernel, stream, options, false);
        }

        public static RecordingSession Start(SignalKernel kernel, Stream output, RecordingOptions? options = null, bool leaveOpen = false) => new RecordingSession(kernel, output, options, leaveOpen);
    }

    public static class SignalKernelRecordingExtensions
    {
        public static RecordingSession StartRecording(this SignalKernel kernel, string filePath, RecordingOptions? options = null) => EvidenceRecorder.Start(kernel, filePath, options);

        public static RecordingSession StartRecording(this SignalKernel kernel, Stream output, RecordingOptions? options = null, bool leaveOpen = false) => EvidenceRecorder.Start(kernel, output, options, leaveOpen);
    }

    public sealed class RecordingSession : IDisposable, IKernelObserver
    {
        private readonly SignalKernel _kernel;
        private readonly Stream _output;
        private readonly RecordingOptions _options;
        private readonly bool _leaveOpen;
        private readonly List<CoverageGap> _gaps = new List<CoverageGap>();
        private readonly StringBuilder _hashed = new StringBuilder();
        private IDisposable? _subscription;
        private long _sequence;
        private bool _stopped;
        private RecordingSummary? _summary;

        internal RecordingSession(SignalKernel kernel, Stream output, RecordingOptions? options, bool leaveOpen)
        {
            _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _options = options ?? new RecordingOptions();
            _leaveOpen = leaveOpen;
            WriteHeader();
            var snapshot = _kernel.State.GetSnapshot();
            if (_kernel.CurrentTick > 0 || snapshot.Revision > 0)
            {
                AddGap(new CoverageGap(CoverageGapKind.StartedMidSession, "Recording started after the kernel had already advanced; only the state at the start of recording is included as the baseline."));
                WriteEntry(new EvidenceEntry(0, _kernel.CurrentTick, EvidenceEntryKind.CoverageGap, null, null, null, null, null, null, null, null, "StartedMidSession"));
                foreach (var pair in snapshot.Documents)
                {
                    WriteEntry(new EvidenceEntry(0, _kernel.CurrentTick, EvidenceEntryKind.StatePublished, null, null, null, null, null, pair.Value, snapshot.Hash, pair.Key, "baseline"));
                }
            }

            _subscription = _kernel.Subscribe(this);
            IsActive = true;
        }

        public bool IsActive { get; private set; }

        public long EntryCount => _sequence;

        public ObservationCoverage Coverage => new ObservationCoverage(new List<CoverageGap>(_gaps));

        void IKernelObserver.OnEntry(EvidenceEntry entry)
        {
            if (_stopped)
                return;
            if (entry.Kind == EvidenceEntryKind.CoverageGap)
            {
                AddGap(new CoverageGap(CoverageGapKind.StateSourceUnavailable, entry.Detail ?? "A coverage gap was reported."));
            }

            WriteEntry(Redact(entry));
        }

        public RecordingSummary Stop()
        {
            if (_summary != null)
                return _summary;
            _stopped = true;
            IsActive = false;
            _subscription?.Dispose();
            _subscription = null;
            var hash = ContentHash.FromBytes(Encoding.UTF8.GetBytes(_hashed.ToString()));
            var footer = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["type"] = "footer",
                ["entryCount"] = _sequence,
                ["isComplete"] = true,
                ["contentHash"] = hash.ToString(),
            };
            WriteLine(JsonWriter.Write(footer), false);
            _output.Flush();
            if (!_leaveOpen)
                _output.Dispose();
            _summary = new RecordingSummary(_sequence, true, hash, Coverage, _kernel.ApplicationName);
            return _summary;
        }

        public void Dispose() => Stop();

        private void AddGap(CoverageGap gap) => _gaps.Add(gap);

        private EvidenceEntry Redact(EvidenceEntry entry)
        {
            if (_options.RedactedFields == null || _options.RedactedFields.Count == 0 || entry.Values.Count == 0)
                return entry;
            var redacted = new Dictionary<string, StateValue>(StringComparer.Ordinal);
            var changed = false;
            foreach (var pair in entry.Values)
            {
                if (Contains(_options.RedactedFields, pair.Key))
                {
                    redacted[pair.Key] = StateValue.FromString("***");
                    changed = true;
                }
                else
                {
                    redacted[pair.Key] = pair.Value;
                }
            }

            if (!changed)
                return entry;
            return new EvidenceEntry(entry.Sequence, entry.Tick, entry.Kind, entry.OperationId, entry.NodeId, entry.Capability, entry.Outcome, entry.Reason, redacted, entry.StateHash, entry.DocumentId, entry.Detail);
        }

        private static bool Contains(IReadOnlyCollection<string> values, string target)
        {
            foreach (var value in values)
            {
                if (string.Equals(value, target, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private void WriteHeader()
        {
            var nodes = new List<object>();
            foreach (var node in _kernel.Nodes.All)
            {
                var capabilities = new List<object>();
                foreach (var capability in node.Capabilities)
                    capabilities.Add(capability.Name);
                nodes.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["nodeId"] = node.NodeId, ["capabilities"] = capabilities });
            }

            var documents = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var schema in _kernel.State.Schemas)
            {
                var fields = new List<object>();
                foreach (var field in schema.Fields)
                {
                    fields.Add(
                        new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            ["name"] = field.Name,
                            ["kind"] = field.Kind.ToString(),
                            ["required"] = field.Required,
                        }
                    );
                }

                documents[schema.DocumentId] = fields;
            }

            var header = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["type"] = "header",
                ["formatVersion"] = (long)RecordingFormat.CurrentFormatVersion,
                ["appName"] = _kernel.ApplicationName,
                ["nodes"] = nodes,
                ["documents"] = documents,
            };
            if (_options.DiagnosticTimestampProvider != null)
            {
                header["recordedAt"] = _options.DiagnosticTimestampProvider().ToString("o");
            }

            WriteLine(JsonWriter.Write(header), true);
        }

        private void WriteEntry(EvidenceEntry entry)
        {
            var numbered = new EvidenceEntry(++_sequence, entry.Tick, entry.Kind, entry.OperationId, entry.NodeId, entry.Capability, entry.Outcome, entry.Reason, entry.Values, entry.StateHash, entry.DocumentId, entry.Detail);
            WriteLine(JsonWriter.Write(RecordingFormat.EntryToJson(numbered)), true);
            if (_options.FlushPerEntry)
                _output.Flush();
        }

        private void WriteLine(string line, bool hashed)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            _output.Write(bytes, 0, bytes.Length);
            if (hashed)
                _hashed.Append(line).Append('\n');
        }
    }
}
