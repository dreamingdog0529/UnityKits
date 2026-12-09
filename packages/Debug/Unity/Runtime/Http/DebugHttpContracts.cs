using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http
{
    internal static class DebugHttpJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

        public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }

    public sealed class DebugHttpErrorResponse
    {
        public string Code { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }

    public sealed class DebugHealthResponse
    {
        public string Status { get; set; } = "ok";

        public int ProtocolVersion { get; set; } = DebugConnectionFile.CurrentProtocolVersion;

        public long Revision { get; set; }

        public int SectionCount { get; set; }

        public int NodeCount { get; set; }

        public int PendingCommandCount { get; set; }

        public bool IsRecording { get; set; }

        public string? CurrentRecordingId { get; set; }

        public string? LastRecordingId { get; set; }
    }

    public sealed class DebugSectionDto
    {
        public string Name { get; set; } = string.Empty;

        public JsonElement? Data { get; set; }

        public string? Error { get; set; }

        internal static DebugSectionDto FromSnapshot(SignalSectionSnapshot section) =>
            new()
            {
                Name = section.Name,
                Data = section.Data,
                Error = section.Error,
            };
    }

    public sealed class DebugRangeDto
    {
        public double Min { get; set; }

        public double Max { get; set; }

        public double? Step { get; set; }
    }

    public sealed class DebugNodeDto
    {
        public string Id { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public SignalNodeKind Kind { get; set; }

        public bool IsEnabled { get; set; }

        public IReadOnlyList<string> Actions { get; set; } = Array.Empty<string>();

        public JsonElement? Value { get; set; }

        public string? ParentId { get; set; }

        public DebugRangeDto? Range { get; set; }

        public IReadOnlyList<string>? Options { get; set; }

        public Dictionary<string, JsonElement>? Attributes { get; set; }

        public string? Error { get; set; }

        internal static DebugNodeDto FromSnapshot(SignalNodeSnapshot node)
        {
            Dictionary<string, JsonElement>? attrs = null;
            if (node.Attributes.Count > 0)
            {
                attrs = new Dictionary<string, JsonElement>(node.Attributes.Count, StringComparer.Ordinal);
                foreach (var pair in node.Attributes)
                {
                    attrs[pair.Key] = pair.Value.ToJsonElement();
                }
            }

            return new DebugNodeDto
            {
                Id = node.Id,
                Label = node.Label,
                Kind = node.Kind,
                IsEnabled = node.IsEnabled,
                Actions = node.Actions,
                Value = node.Value.IsNone ? null : node.Value.ToJsonElement(),
                ParentId = node.ParentId,
                Range = node.Range is { } range
                    ? new DebugRangeDto
                    {
                        Min = range.Min,
                        Max = range.Max,
                        Step = range.Step,
                    }
                    : null,
                Options = node.Options?.Values,
                Attributes = attrs,
                Error = node.Error,
            };
        }
    }

    public sealed class DebugSnapshotResponse
    {
        public long Revision { get; set; }

        public DateTimeOffset CapturedAtUtc { get; set; }

        public IReadOnlyList<DebugSectionDto> Sections { get; set; } = Array.Empty<DebugSectionDto>();

        public IReadOnlyList<DebugNodeDto> Nodes { get; set; } = Array.Empty<DebugNodeDto>();

        internal static DebugSnapshotResponse FromSnapshot(SignalStateSnapshot snapshot)
        {
            var sections = new DebugSectionDto[snapshot.Sections.Count];
            for (var i = 0; i < snapshot.Sections.Count; i++)
            {
                sections[i] = DebugSectionDto.FromSnapshot(snapshot.Sections[i]);
            }

            var nodes = new DebugNodeDto[snapshot.Nodes.Count];
            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                nodes[i] = DebugNodeDto.FromSnapshot(snapshot.Nodes[i]);
            }

            return new DebugSnapshotResponse
            {
                Revision = snapshot.Revision,
                CapturedAtUtc = snapshot.CapturedAtUtc,
                Sections = sections,
                Nodes = nodes,
            };
        }
    }

    public sealed class DebugSectionsResponse
    {
        public long Revision { get; set; }

        public IReadOnlyList<DebugSectionDto> Sections { get; set; } = Array.Empty<DebugSectionDto>();
    }

    public sealed class DebugNodesResponse
    {
        public long Revision { get; set; }

        public IReadOnlyList<DebugNodeDto> Nodes { get; set; } = Array.Empty<DebugNodeDto>();
    }

    public sealed class DebugCommandRequest
    {
        public string NodeId { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public Dictionary<string, JsonElement>? Arguments { get; set; }

        public bool? Wait { get; set; }
    }

    public sealed class DebugCommandResponse
    {
        public string CommandId { get; set; } = string.Empty;

        public string NodeId { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public SignalCommandStatus Status { get; set; }

        public bool IsSuccess { get; set; }

        public string? ErrorCode { get; set; }

        public string? Message { get; set; }

        public long Revision { get; set; }

        public DateTimeOffset CompletedAtUtc { get; set; }

        public Dictionary<string, JsonElement>? Payload { get; set; }

        internal static DebugCommandResponse FromResult(SignalCommandResult result)
        {
            Dictionary<string, JsonElement>? payload = null;
            if (result.Result.Payload.Count > 0)
            {
                payload = new Dictionary<string, JsonElement>(result.Result.Payload.Count, StringComparer.Ordinal);
                foreach (var pair in result.Result.Payload)
                {
                    payload[pair.Key] = pair.Value.ToJsonElement();
                }
            }

            return new DebugCommandResponse
            {
                CommandId = result.CommandId,
                NodeId = result.Command.NodeId,
                Action = result.Command.Action,
                Status = result.Status,
                IsSuccess = result.IsSuccess,
                ErrorCode = result.Result.ErrorCode,
                Message = result.Result.Message,
                Revision = result.Revision,
                CompletedAtUtc = result.CompletedAtUtc,
                Payload = payload,
            };
        }

        internal static DebugCommandResponse Pending(string commandId, SignalCommand command, long revision) =>
            new()
            {
                CommandId = commandId,
                NodeId = command.NodeId,
                Action = command.Action,
                Status = SignalCommandStatus.Pending,
                IsSuccess = false,
                Revision = revision,
            };
    }

    public sealed class DebugCancelCommandResponse
    {
        public string CommandId { get; set; } = string.Empty;

        public bool Cancelled { get; set; }
    }

    public sealed class DebugWaitRequest
    {
        public string NodeId { get; set; } = string.Empty;

        public JsonElement? Value { get; set; }

        public bool? Enabled { get; set; }

        public int? TimeoutMs { get; set; }
    }

    public sealed class DebugWaitResponse
    {
        public bool Matched { get; set; }

        public long Revision { get; set; }

        public DebugNodeDto? Node { get; set; }
    }

    public sealed class DebugRecordingStartRequest
    {
        public string? RecordingId { get; set; }
    }

    public sealed class DebugRecordingStartResponse
    {
        public string RecordingId { get; set; } = string.Empty;

        public bool IsRecording { get; set; } = true;
    }

    public sealed class DebugRecordingStopResponse
    {
        public string RecordingId { get; set; } = string.Empty;

        public int StepCount { get; set; }

        public DateTimeOffset StartedAtUtc { get; set; }

        public DateTimeOffset EndedAtUtc { get; set; }
    }

    public sealed class DebugRecordingsResponse
    {
        public bool IsRecording { get; set; }

        public string? CurrentRecordingId { get; set; }

        public string? LastRecordingId { get; set; }

        public IReadOnlyList<string> RecordingIds { get; set; } = Array.Empty<string>();
    }

    public sealed class DebugReplayRequest
    {
        public string? RecordingId { get; set; }

        public bool StopOnFailure { get; set; }

        public bool CompareFinalSnapshot { get; set; } = true;
    }

    public sealed class DebugReplayDiffDto
    {
        public SignalStateDiffKind Kind { get; set; }

        public string TargetId { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }

    public sealed class DebugReplayResponse
    {
        public string RecordingId { get; set; } = string.Empty;

        public bool IsSuccess { get; set; }

        public int ExecutedStepCount { get; set; }

        public bool SnapshotMatched { get; set; }

        public IReadOnlyList<DebugReplayDiffDto> Diffs { get; set; } = Array.Empty<DebugReplayDiffDto>();

        internal static DebugReplayResponse FromResult(SignalReplayResult result)
        {
            var diffs = Array.Empty<DebugReplayDiffDto>();
            if (result.Comparison is { Diffs.Count: > 0 } comparison)
            {
                diffs = new DebugReplayDiffDto[comparison.Diffs.Count];
                for (var i = 0; i < comparison.Diffs.Count; i++)
                {
                    var d = comparison.Diffs[i];
                    diffs[i] = new DebugReplayDiffDto
                    {
                        Kind = d.Kind,
                        TargetId = d.TargetId,
                        Message = d.Message,
                    };
                }
            }

            return new DebugReplayResponse
            {
                RecordingId = result.RecordingId,
                IsSuccess = result.IsSuccess,
                ExecutedStepCount = result.Steps.Count,
                SnapshotMatched = result.Comparison is null || result.Comparison.IsMatch,
                Diffs = diffs,
            };
        }
    }
}
