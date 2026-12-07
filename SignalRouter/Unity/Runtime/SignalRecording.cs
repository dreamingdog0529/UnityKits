using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace UnityKits.SignalRouter
{
    public sealed class SignalRecordingStep
    {
        public SignalRecordingStep(
            int sequence,
            SignalCommand command,
            SignalCommandResult result,
            SignalStateSnapshot afterSnapshot
        )
        {
            Sequence = sequence;
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Result = result ?? throw new ArgumentNullException(nameof(result));
            AfterSnapshot = afterSnapshot ?? throw new ArgumentNullException(nameof(afterSnapshot));
        }

        public int Sequence { get; }

        public SignalCommand Command { get; }

        public SignalCommandResult Result { get; }

        public SignalStateSnapshot AfterSnapshot { get; }
    }

    public sealed class SignalRecording
    {
        public const int CurrentFormatVersion = 1;

        private static readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        public SignalRecording(
            string id,
            DateTimeOffset startedAtUtc,
            DateTimeOffset stoppedAtUtc,
            SignalStateSnapshot initialSnapshot,
            IReadOnlyList<SignalRecordingStep> steps,
            SignalStateSnapshot finalSnapshot
        )
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Recording id must not be empty.", nameof(id));
            }

            Id = id;
            StartedAtUtc = startedAtUtc;
            StoppedAtUtc = stoppedAtUtc;
            InitialSnapshot = initialSnapshot ?? throw new ArgumentNullException(nameof(initialSnapshot));
            Steps = steps is null
                ? Array.Empty<SignalRecordingStep>()
                : new List<SignalRecordingStep>(steps).AsReadOnly();
            FinalSnapshot = finalSnapshot ?? throw new ArgumentNullException(nameof(finalSnapshot));
        }

        public string Id { get; }

        public DateTimeOffset StartedAtUtc { get; }

        public DateTimeOffset StoppedAtUtc { get; }

        public SignalStateSnapshot InitialSnapshot { get; }

        public IReadOnlyList<SignalRecordingStep> Steps { get; }

        public SignalStateSnapshot FinalSnapshot { get; }

        public string ToJson()
        {
            var dto = ToDto(this);
            return JsonSerializer.Serialize(dto, _jsonOptions);
        }

        public static SignalRecording FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("JSON must not be empty.", nameof(json));
            }

            var dto = JsonSerializer.Deserialize<RecordingDto>(json, _jsonOptions)
                ?? throw new FormatException("Recording JSON deserialized to null.");
            if (dto.FormatVersion != CurrentFormatVersion)
            {
                throw new FormatException("Unsupported recording format version: " + dto.FormatVersion);
            }

            return FromDto(dto);
        }

        private static RecordingDto ToDto(SignalRecording recording)
        {
            var steps = new List<StepDto>(recording.Steps.Count);
            for (var i = 0; i < recording.Steps.Count; i++)
            {
                var step = recording.Steps[i];
                steps.Add(
                    new StepDto
                    {
                        Sequence = step.Sequence,
                        CommandId = step.Result.CommandId,
                        NodeId = step.Command.NodeId,
                        Action = step.Command.Action,
                        Arguments =
                            step.Command.Arguments.Count > 0
                                ? new Dictionary<string, SignalValue>(step.Command.Arguments, StringComparer.Ordinal)
                                : null,
                        CorrelationId = step.Command.CorrelationId,
                        Status = step.Result.Status.ToString(),
                        ErrorCode = step.Result.ErrorCode,
                        ErrorMessage = step.Result.ErrorMessage,
                        CompletedAtUtc = step.Result.CompletedAtUtc,
                        AfterSnapshot = SnapshotToDto(step.AfterSnapshot),
                    }
                );
            }

            return new RecordingDto
            {
                FormatVersion = CurrentFormatVersion,
                Id = recording.Id,
                StartedAtUtc = recording.StartedAtUtc,
                StoppedAtUtc = recording.StoppedAtUtc,
                InitialSnapshot = SnapshotToDto(recording.InitialSnapshot),
                Steps = steps,
                FinalSnapshot = SnapshotToDto(recording.FinalSnapshot),
            };
        }

        private static SignalRecording FromDto(RecordingDto dto)
        {
            var initial = SnapshotFromDto(dto.InitialSnapshot ?? throw new FormatException("Missing initialSnapshot."));
            var final = SnapshotFromDto(dto.FinalSnapshot ?? throw new FormatException("Missing finalSnapshot."));
            var steps = new List<SignalRecordingStep>();
            if (dto.Steps is not null)
            {
                for (var i = 0; i < dto.Steps.Count; i++)
                {
                    var s = dto.Steps[i];
                    var command = new SignalCommand(
                        s.NodeId ?? throw new FormatException("Missing nodeId."),
                        s.Action ?? throw new FormatException("Missing action."),
                        s.Arguments,
                        s.CorrelationId
                    );
                    if (!Enum.TryParse<SignalStatus>(s.Status, out var status))
                    {
                        throw new FormatException("Unknown command status: " + s.Status);
                    }

                    var result = new SignalCommandResult(
                        s.CommandId ?? string.Empty,
                        command,
                        status,
                        s.ErrorCode,
                        s.ErrorMessage,
                        s.CompletedAtUtc
                    );
                    var after = SnapshotFromDto(s.AfterSnapshot ?? throw new FormatException("Missing afterSnapshot."));
                    steps.Add(new SignalRecordingStep(s.Sequence, command, result, after));
                }
            }

            return new SignalRecording(
                dto.Id ?? throw new FormatException("Missing recording id."),
                dto.StartedAtUtc,
                dto.StoppedAtUtc,
                initial,
                steps,
                final
            );
        }

        private static SnapshotDto SnapshotToDto(SignalStateSnapshot snapshot)
        {
            var nodes = new List<NodeDto>(snapshot.Nodes.Count);
            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                var n = snapshot.Nodes[i];
                nodes.Add(
                    new NodeDto
                    {
                        Id = n.Id,
                        Kind = n.Kind.ToString(),
                        IsEnabled = n.IsEnabled,
                        Value = n.Value,
                        Label = n.Label,
                        ParentId = n.ParentId,
                        Actions = new List<string>(n.Actions),
                        Attributes =
                            n.Attributes.Count > 0
                                ? new Dictionary<string, SignalValue>(n.Attributes, StringComparer.Ordinal)
                                : null,
                        Range = n.Range is null
                            ? null
                            : new RangeDto
                            {
                                Min = n.Range.Min,
                                Max = n.Range.Max,
                                Step = n.Range.Step,
                            },
                        Options = n.Options is null ? null : new List<string>(n.Options.Items),
                    }
                );
            }

            Dictionary<string, Dictionary<string, SignalValue>>? states = null;
            if (snapshot.States.Count > 0)
            {
                states = new Dictionary<string, Dictionary<string, SignalValue>>(
                    snapshot.States.Count,
                    StringComparer.Ordinal
                );
                foreach (var source in snapshot.States)
                {
                    states[source.Key] = new Dictionary<string, SignalValue>(source.Value, StringComparer.Ordinal);
                }
            }

            return new SnapshotDto
            {
                Revision = snapshot.Revision,
                CapturedAtUtc = snapshot.CapturedAtUtc,
                Digest = snapshot.Digest,
                Nodes = nodes,
                States = states,
            };
        }

        private static SignalStateSnapshot SnapshotFromDto(SnapshotDto dto)
        {
            var nodes = new List<SignalNodeSnapshot>();
            if (dto.Nodes is not null)
            {
                for (var i = 0; i < dto.Nodes.Count; i++)
                {
                    var n = dto.Nodes[i];
                    if (!Enum.TryParse<SignalNodeKind>(n.Kind, out var kind))
                    {
                        kind = SignalNodeKind.Custom;
                    }

                    var range = n.Range is null ? null : new SignalRange(n.Range.Min, n.Range.Max, n.Range.Step);
                    var options = n.Options is null || n.Options.Count == 0 ? null : new SignalOptions(n.Options);
                    nodes.Add(
                        new SignalNodeSnapshot(
                            n.Id ?? throw new FormatException("Missing node id."),
                            kind,
                            n.IsEnabled,
                            n.Actions ?? new List<string>(),
                            n.Value,
                            n.Label,
                            n.ParentId,
                            n.Attributes,
                            range,
                            options
                        )
                    );
                }
            }

            Dictionary<string, IReadOnlyDictionary<string, SignalValue>>? states = null;
            if (dto.States is not null)
            {
                states = new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>(
                    dto.States.Count,
                    StringComparer.Ordinal
                );
                foreach (var source in dto.States)
                {
                    states[source.Key] = source.Value;
                }
            }

            return new SignalStateSnapshot(dto.Revision, dto.CapturedAtUtc, nodes, states);
        }

        private sealed class RecordingDto
        {
            public int FormatVersion { get; set; }
            public string? Id { get; set; }
            public DateTimeOffset StartedAtUtc { get; set; }
            public DateTimeOffset StoppedAtUtc { get; set; }
            public SnapshotDto? InitialSnapshot { get; set; }
            public List<StepDto>? Steps { get; set; }
            public SnapshotDto? FinalSnapshot { get; set; }
        }

        private sealed class StepDto
        {
            public int Sequence { get; set; }
            public string? CommandId { get; set; }
            public string? NodeId { get; set; }
            public string? Action { get; set; }
            public Dictionary<string, SignalValue>? Arguments { get; set; }
            public string? CorrelationId { get; set; }
            public string? Status { get; set; }
            public string? ErrorCode { get; set; }
            public string? ErrorMessage { get; set; }
            public DateTimeOffset CompletedAtUtc { get; set; }
            public SnapshotDto? AfterSnapshot { get; set; }
        }

        private sealed class SnapshotDto
        {
            public long Revision { get; set; }
            public DateTimeOffset CapturedAtUtc { get; set; }
            public string? Digest { get; set; }
            public List<NodeDto>? Nodes { get; set; }
            public Dictionary<string, Dictionary<string, SignalValue>>? States { get; set; }
        }

        private sealed class NodeDto
        {
            public string? Id { get; set; }
            public string? Kind { get; set; }
            public bool IsEnabled { get; set; }
            public SignalValue Value { get; set; }
            public string? Label { get; set; }
            public string? ParentId { get; set; }
            public List<string>? Actions { get; set; }
            public Dictionary<string, SignalValue>? Attributes { get; set; }
            public RangeDto? Range { get; set; }
            public List<string>? Options { get; set; }
        }

        private sealed class RangeDto
        {
            public double Min { get; set; }
            public double Max { get; set; }
            public double? Step { get; set; }
        }
    }

    public interface ISignalRecordingStore
    {
        void Save(SignalRecording recording);

        bool TryLoad(string id, out SignalRecording? recording);

        IReadOnlyList<string> ListIds();

        bool Delete(string id);
    }

    public sealed class InMemorySignalRecordingStore : ISignalRecordingStore
    {
        private readonly ConcurrentDictionary<string, string> _recordings = new ConcurrentDictionary<string, string>(
            StringComparer.Ordinal
        );

        public void Save(SignalRecording recording)
        {
            if (recording is null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            _recordings[recording.Id] = recording.ToJson();
        }

        public bool TryLoad(string id, out SignalRecording? recording)
        {
            if (!string.IsNullOrWhiteSpace(id) && _recordings.TryGetValue(id, out var json))
            {
                recording = SignalRecording.FromJson(json);
                return true;
            }

            recording = null;
            return false;
        }

        public IReadOnlyList<string> ListIds()
        {
            var ids = new List<string>(_recordings.Keys);
            ids.Sort(StringComparer.Ordinal);
            return ids.AsReadOnly();
        }

        public bool Delete(string id) => !string.IsNullOrWhiteSpace(id) && _recordings.TryRemove(id, out _);
    }

    public sealed class FileSignalRecordingStore : ISignalRecordingStore
    {
        private const string FileExtension = ".signalrecording.json";

        private readonly string _rootDirectory;

        public FileSignalRecordingStore(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Root directory must not be empty.", nameof(rootDirectory));
            }

            _rootDirectory = Path.GetFullPath(rootDirectory);
        }

        public string RootDirectory => _rootDirectory;

        public void Save(SignalRecording recording)
        {
            if (recording is null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            var path = ResolvePath(recording.Id);
            Directory.CreateDirectory(_rootDirectory);
            var tempPath = path + ".tmp";
            File.WriteAllText(tempPath, recording.ToJson(), Encoding.UTF8);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            File.Move(tempPath, path);
        }

        public bool TryLoad(string id, out SignalRecording? recording)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                recording = null;
                return false;
            }

            var path = ResolvePath(id);
            if (!File.Exists(path))
            {
                recording = null;
                return false;
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            recording = SignalRecording.FromJson(json);
            return true;
        }

        public IReadOnlyList<string> ListIds()
        {
            if (!Directory.Exists(_rootDirectory))
            {
                return Array.Empty<string>();
            }

            var files = Directory.GetFiles(_rootDirectory, "*" + FileExtension);
            var ids = new List<string>(files.Length);
            for (var i = 0; i < files.Length; i++)
            {
                var name = Path.GetFileName(files[i]);
                if (name.EndsWith(FileExtension, StringComparison.Ordinal))
                {
                    ids.Add(name.Substring(0, name.Length - FileExtension.Length));
                }
            }

            ids.Sort(StringComparer.Ordinal);
            return ids.AsReadOnly();
        }

        public bool Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            var path = ResolvePath(id);
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }

        private string ResolvePath(string id)
        {
            ValidateId(id);
            return Path.Combine(_rootDirectory, id + FileExtension);
        }

        private static void ValidateId(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Recording id must not be empty.", nameof(id));
            }

            for (var i = 0; i < id.Length; i++)
            {
                var ch = id[i];
                if (
                    ch == '/'
                    || ch == '\\'
                    || ch == ':'
                    || ch == '\0'
                    || (ch == '.' && i + 1 < id.Length && id[i + 1] == '.')
                )
                {
                    throw new ArgumentException("Recording id contains invalid path characters: " + id, nameof(id));
                }
            }
        }
    }
}
