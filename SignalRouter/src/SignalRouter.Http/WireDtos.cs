using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Http
{
    public static class SignalRouterHttpRoutes
    {
        public const string Nodes = "/v1/nodes";
        public const string Operations = "/v1/operations";
        public const string Invocations = "/v1/invocations";
        public const string RecordingStart = "/v1/recording/start";
        public const string RecordingStop = "/v1/recording/stop";
        public const string Replay = "/v1/replay";

        public static string NodeById(string nodeId) => Nodes + "/" + Uri.EscapeDataString(nodeId);

        public static string OperationById(string operationId) => Operations + "/" + Uri.EscapeDataString(operationId);
    }

    public static class SignalRouterWireJson
    {
        public static JsonSerializerOptions Options { get; } =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                WriteIndented = false,
            };

        public static object? ToJsonObject(FieldValue value)
        {
            return value.Kind switch
            {
                FieldValueKind.Null => null,
                FieldValueKind.String => value.AsString,
                FieldValueKind.Integer => value.AsInteger,
                FieldValueKind.Boolean => value.AsBoolean,
                FieldValueKind.Float => value.AsFloat,
                _ => null,
            };
        }

        public static FieldValue FromJsonElement(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Null => FieldValue.Null,
                JsonValueKind.String => FieldValue.FromString(element.GetString() ?? string.Empty),
                JsonValueKind.True => FieldValue.FromBoolean(true),
                JsonValueKind.False => FieldValue.FromBoolean(false),
                JsonValueKind.Number => element.TryGetInt64(out var integer) ? FieldValue.FromInt64(integer) : FieldValue.FromDouble(element.GetDouble()),
                _ => throw new FormatException("Unsupported JSON value kind for FieldValue: " + element.ValueKind),
            };
        }
    }

    public sealed class CapabilityStateDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("available")]
        public bool Available { get; set; }
    }

    public sealed class NodeSummaryDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("parent")]
        public string? Parent { get; set; }

        [JsonPropertyName("visibleChildCount")]
        public int VisibleChildCount { get; set; }

        [JsonPropertyName("attributes")]
        public Dictionary<string, object?> Attributes { get; set; } = new Dictionary<string, object?>(StringComparer.Ordinal);

        [JsonPropertyName("capabilities")]
        public List<CapabilityStateDto> Capabilities { get; set; } = new List<CapabilityStateDto>();
    }

    public sealed class NodesResponseDto
    {
        [JsonPropertyName("nodes")]
        public List<NodeSummaryDto> Nodes { get; set; } = new List<NodeSummaryDto>();
    }

    public sealed class InvocationRequestDto
    {
        [JsonPropertyName("nodeId")]
        public string NodeId { get; set; } = string.Empty;

        [JsonPropertyName("capabilityId")]
        public string CapabilityId { get; set; } = string.Empty;

        [JsonPropertyName("arguments")]
        public Dictionary<string, JsonElement>? Arguments { get; set; }

        [JsonPropertyName("correlationId")]
        public string? CorrelationId { get; set; }

        [JsonPropertyName("waitForCompletion")]
        public bool WaitForCompletion { get; set; } = true;
    }

    public sealed class OperationResponseDto
    {
        [JsonPropertyName("operationId")]
        public string OperationId { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("outcome")]
        public string? Outcome { get; set; }

        [JsonPropertyName("reason")]
        public string? Reason { get; set; }

        [JsonPropertyName("sideEffectDispatched")]
        public bool SideEffectDispatched { get; set; }

        [JsonPropertyName("sideEffectStarted")]
        public bool SideEffectStarted { get; set; }
    }

    public sealed class RecordingStartRequestDto
    {
        [JsonPropertyName("scope")]
        public string? Scope { get; set; }
    }

    public sealed class RecordingResponseDto
    {
        [JsonPropertyName("recordingId")]
        public string RecordingId { get; set; } = string.Empty;

        [JsonPropertyName("isRecording")]
        public bool IsRecording { get; set; }

        [JsonPropertyName("reason")]
        public string? Reason { get; set; }
    }

    public sealed class ReplayRequestDto
    {
        [JsonPropertyName("recording")]
        public string? Recording { get; set; }
    }

    public sealed class SemanticDiffEntryDto
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        [JsonPropertyName("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonPropertyName("expected")]
        public string Expected { get; set; } = string.Empty;

        [JsonPropertyName("actual")]
        public string Actual { get; set; } = string.Empty;
    }

    public sealed class ReplayResponseDto
    {
        [JsonPropertyName("recording")]
        public string Recording { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("refusalCode")]
        public string? RefusalCode { get; set; }

        [JsonPropertyName("detailCode")]
        public string? DetailCode { get; set; }

        [JsonPropertyName("diff")]
        public List<SemanticDiffEntryDto>? Diff { get; set; }
    }

    public sealed class ErrorResponseDto
    {
        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonPropertyName("error")]
        public string Error { get; set; } = string.Empty;
    }
}
