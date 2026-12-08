using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter.Http
{
    public static class SignalHttpRoutes
    {
        public const string Status = "/v1/status";
        public const string Nodes = "/v1/nodes";
        public const string Snapshot = "/v1/snapshot";
        public const string Commands = "/v1/commands";
        public const string Wait = "/v1/wait";
        public const string Recordings = "/v1/recordings";
        public const string RecordingStart = "/v1/recordings/start";
        public const string RecordingStop = "/v1/recordings/stop";
        public const string Replay = "/v1/replay";

        public static string NodeById(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(nodeId));
            }

            return Nodes + "/" + Uri.EscapeDataString(nodeId);
        }

        public static string CommandById(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty.", nameof(commandId));
            }

            return Commands + "/" + Uri.EscapeDataString(commandId);
        }

        public static string CancelCommandById(string commandId) => CommandById(commandId) + "/cancel";
    }

    public static class SignalHttpJson
    {
        public static JsonSerializerOptions Options { get; } =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
    }

    public sealed class SignalStatusDto
    {
        public int ProtocolVersion { get; set; }
        public long Revision { get; set; }
        public int NodeCount { get; set; }
        public int PendingCommandCount { get; set; }
        public bool IsRecording { get; set; }
        public string? CurrentRecordingId { get; set; }
        public string? LastRecordingId { get; set; }
    }

    public sealed class SignalRangeDto
    {
        public double Min { get; set; }
        public double Max { get; set; }
        public double? Step { get; set; }
    }

    public sealed class SignalNodeDto
    {
        public string Id { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public bool IsEnabled { get; set; }
        public SignalValue Value { get; set; }
        public string? Label { get; set; }
        public string? ParentId { get; set; }
        public List<string> Actions { get; set; } = new List<string>();
        public Dictionary<string, SignalValue>? Attributes { get; set; }
        public SignalRangeDto? Range { get; set; }
        public List<string>? Options { get; set; }
    }

    public sealed class SignalNodesResponseDto
    {
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();
    }

    public sealed class SignalSnapshotResponseDto
    {
        public long Revision { get; set; }
        public DateTimeOffset CapturedAtUtc { get; set; }
        public string Digest { get; set; } = string.Empty;
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();
        public Dictionary<string, Dictionary<string, SignalValue>>? States { get; set; }
    }

    public sealed class SignalCommandRequestDto
    {
        public string NodeId { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public Dictionary<string, SignalValue>? Arguments { get; set; }
        public string? CorrelationId { get; set; }
        public bool WaitForCompletion { get; set; } = true;
    }

    public sealed class SignalCommandResponseDto
    {
        public string CommandId { get; set; } = string.Empty;
        public string NodeId { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public sealed class SignalCancelCommandResponseDto
    {
        public string CommandId { get; set; } = string.Empty;
        public bool Cancelled { get; set; }
    }

    public sealed class SignalWaitRequestDto
    {
        public string NodeId { get; set; } = string.Empty;
        public bool HasExpectedValue { get; set; }
        public SignalValue ExpectedValue { get; set; }
        public bool? ExpectedEnabled { get; set; }
        public int TimeoutMs { get; set; } = 5000;
    }

    public sealed class SignalWaitResponseDto
    {
        public string NodeId { get; set; } = string.Empty;
        public bool Matched { get; set; }
        public SignalNodeDto? Node { get; set; }
    }

    public sealed class SignalRecordingStartRequestDto
    {
        public string? RecordingId { get; set; }
    }

    public sealed class SignalRecordingResponseDto
    {
        public string RecordingId { get; set; } = string.Empty;
        public bool IsRecording { get; set; }
        public int StepCount { get; set; }
    }

    public sealed class SignalRecordingsResponseDto
    {
        public List<string> Recordings { get; set; } = new List<string>();
    }

    public sealed class SignalReplayRequestDto
    {
        public string? RecordingId { get; set; }
    }

    public sealed class SignalDiffEntryDto
    {
        public string Path { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string? Expected { get; set; }
        public string? Actual { get; set; }
    }

    public sealed class SignalReplayResponseDto
    {
        public string RecordingId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int CompletedSteps { get; set; }
        public int TotalSteps { get; set; }
        public int? FailedStepSequence { get; set; }
        public string? Error { get; set; }
        public List<SignalDiffEntryDto>? Differences { get; set; }
    }

    public sealed class SignalErrorResponseDto
    {
        public string Code { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }
}
