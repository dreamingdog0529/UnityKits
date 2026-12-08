using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter.Http
{
    /// <summary>
    /// Defines HTTP route paths and URL builders for the SignalRouter v1 API.
    /// </summary>
    public static class SignalHttpRoutes
    {
        /// <summary>
        /// Route for retrieving server and host status.
        /// </summary>
        public const string Status = "/v1/status";

        /// <summary>
        /// Route for listing or querying registered signal nodes.
        /// </summary>
        public const string Nodes = "/v1/nodes";

        /// <summary>
        /// Route for capturing a full host state snapshot.
        /// </summary>
        public const string Snapshot = "/v1/snapshot";

        /// <summary>
        /// Route for submitting or querying signal commands.
        /// </summary>
        public const string Commands = "/v1/commands";

        /// <summary>
        /// Route for waiting until a signal node matches a condition.
        /// </summary>
        public const string Wait = "/v1/wait";

        /// <summary>
        /// Route for listing saved recordings.
        /// </summary>
        public const string Recordings = "/v1/recordings";

        /// <summary>
        /// Route for starting a new command recording.
        /// </summary>
        public const string RecordingStart = "/v1/recordings/start";

        /// <summary>
        /// Route for stopping the active command recording.
        /// </summary>
        public const string RecordingStop = "/v1/recordings/stop";

        /// <summary>
        /// Route for replaying a saved recording and comparing state.
        /// </summary>
        public const string Replay = "/v1/replay";

        /// <summary>
        /// Builds the route path for a specific signal node.
        /// </summary>
        /// <param name="nodeId">The node identifier.</param>
        /// <returns>The escaped node route path.</returns>
        public static string NodeById(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(nodeId));
            }

            return Nodes + "/" + Uri.EscapeDataString(nodeId);
        }

        /// <summary>
        /// Builds the route path for querying a specific command.
        /// </summary>
        /// <param name="commandId">The command identifier.</param>
        /// <returns>The escaped command route path.</returns>
        public static string CommandById(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty.", nameof(commandId));
            }

            return Commands + "/" + Uri.EscapeDataString(commandId);
        }

        /// <summary>
        /// Builds the route path for cancelling a pending command.
        /// </summary>
        /// <param name="commandId">The command identifier.</param>
        /// <returns>The escaped command cancellation route path.</returns>
        public static string CancelCommandById(string commandId) => CommandById(commandId) + "/cancel";
    }

    /// <summary>
    /// Provides shared JSON serialization options for SignalRouter HTTP contracts.
    /// </summary>
    public static class SignalHttpJson
    {
        /// <summary>
        /// Gets the shared <see cref="JsonSerializerOptions"/> used by the HTTP server and client.
        /// </summary>
        public static JsonSerializerOptions Options { get; } =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Status"/>.
    /// </summary>
    public sealed class SignalStatusDto
    {
        /// <summary>
        /// Gets or sets the HTTP protocol version.
        /// </summary>
        public int ProtocolVersion { get; set; }

        /// <summary>
        /// Gets or sets the current host state revision.
        /// </summary>
        public long Revision { get; set; }

        /// <summary>
        /// Gets or sets the number of currently registered signal nodes.
        /// </summary>
        public int NodeCount { get; set; }

        /// <summary>
        /// Gets or sets the number of pending commands in the host queue.
        /// </summary>
        public int PendingCommandCount { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether command recording is currently active.
        /// </summary>
        public bool IsRecording { get; set; }

        /// <summary>
        /// Gets or sets the identifier of the active recording, if any.
        /// </summary>
        public string? CurrentRecordingId { get; set; }

        /// <summary>
        /// Gets or sets the identifier of the most recently completed recording, if any.
        /// </summary>
        public string? LastRecordingId { get; set; }
    }

    /// <summary>
    /// Represents numeric range metadata for a ranged signal node.
    /// </summary>
    public sealed class SignalRangeDto
    {
        /// <summary>
        /// Gets or sets the minimum allowed value.
        /// </summary>
        public double Min { get; set; }

        /// <summary>
        /// Gets or sets the maximum allowed value.
        /// </summary>
        public double Max { get; set; }

        /// <summary>
        /// Gets or sets the optional step increment between values.
        /// </summary>
        public double? Step { get; set; }
    }

    /// <summary>
    /// Represents a serialized snapshot of a single signal node.
    /// </summary>
    public sealed class SignalNodeDto
    {
        /// <summary>
        /// Gets or sets the unique node identifier.
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the string representation of the node kind.
        /// </summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the node is currently enabled.
        /// </summary>
        public bool IsEnabled { get; set; }

        /// <summary>
        /// Gets or sets the current value of the node.
        /// </summary>
        public SignalValue Value { get; set; }

        /// <summary>
        /// Gets or sets the optional human-readable label for the node.
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// Gets or sets the optional parent node identifier.
        /// </summary>
        public string? ParentId { get; set; }

        /// <summary>
        /// Gets or sets the list of action names supported by the node.
        /// </summary>
        public List<string> Actions { get; set; } = new List<string>();

        /// <summary>
        /// Gets or sets optional custom attributes associated with the node.
        /// </summary>
        public Dictionary<string, SignalValue>? Attributes { get; set; }

        /// <summary>
        /// Gets or sets optional numeric range constraints for the node.
        /// </summary>
        public SignalRangeDto? Range { get; set; }

        /// <summary>
        /// Gets or sets optional selectable option values for the node.
        /// </summary>
        public List<string>? Options { get; set; }
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Nodes"/>.
    /// </summary>
    public sealed class SignalNodesResponseDto
    {
        /// <summary>
        /// Gets or sets the list of matching signal nodes.
        /// </summary>
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Snapshot"/>.
    /// </summary>
    public sealed class SignalSnapshotResponseDto
    {
        /// <summary>
        /// Gets or sets the host revision at the time the snapshot was captured.
        /// </summary>
        public long Revision { get; set; }

        /// <summary>
        /// Gets or sets the UTC timestamp when the snapshot was captured.
        /// </summary>
        public DateTimeOffset CapturedAtUtc { get; set; }

        /// <summary>
        /// Gets or sets the deterministic digest hash of the snapshot.
        /// </summary>
        public string Digest { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets all registered nodes included in the snapshot.
        /// </summary>
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();

        /// <summary>
        /// Gets or sets optional custom state provider entries captured in the snapshot.
        /// </summary>
        public Dictionary<string, Dictionary<string, SignalValue>>? States { get; set; }
    }

    /// <summary>
    /// Represents the request payload for submitting a command to <see cref="SignalHttpRoutes.Commands"/>.
    /// </summary>
    public sealed class SignalCommandRequestDto
    {
        /// <summary>
        /// Gets or sets the target signal node identifier.
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the action name to execute on the node.
        /// </summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets optional named arguments for the action.
        /// </summary>
        public Dictionary<string, SignalValue>? Arguments { get; set; }

        /// <summary>
        /// Gets or sets an optional correlation identifier for tracing.
        /// </summary>
        public string? CorrelationId { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the HTTP request should wait for command completion before responding.
        /// </summary>
        public bool WaitForCompletion { get; set; } = true;
    }

    /// <summary>
    /// Represents the response payload describing a submitted or completed command.
    /// </summary>
    public sealed class SignalCommandResponseDto
    {
        /// <summary>
        /// Gets or sets the unique command identifier.
        /// </summary>
        public string CommandId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the target node identifier.
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the requested action name.
        /// </summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the string representation of the command status.
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the machine-readable error code if the command failed or was rejected.
        /// </summary>
        public string? ErrorCode { get; set; }

        /// <summary>
        /// Gets or sets the human-readable error message if the command failed or was rejected.
        /// </summary>
        public string? ErrorMessage { get; set; }
    }

    /// <summary>
    /// Represents the response payload returned when attempting to cancel a command.
    /// </summary>
    public sealed class SignalCancelCommandResponseDto
    {
        /// <summary>
        /// Gets or sets the identifier of the command requested for cancellation.
        /// </summary>
        public string CommandId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the command was cancelled.
        /// </summary>
        public bool Cancelled { get; set; }
    }

    /// <summary>
    /// Represents the request payload for waiting on a signal node via <see cref="SignalHttpRoutes.Wait"/>.
    /// </summary>
    public sealed class SignalWaitRequestDto
    {
        /// <summary>
        /// Gets or sets the identifier of the node to observe.
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="ExpectedValue"/> should be matched.
        /// </summary>
        public bool HasExpectedValue { get; set; }

        /// <summary>
        /// Gets or sets the expected node value when <see cref="HasExpectedValue"/> is <see langword="true"/>.
        /// </summary>
        public SignalValue ExpectedValue { get; set; }

        /// <summary>
        /// Gets or sets an optional expected enabled state for the node.
        /// </summary>
        public bool? ExpectedEnabled { get; set; }

        /// <summary>
        /// Gets or sets the maximum wait duration in milliseconds.
        /// </summary>
        public int TimeoutMs { get; set; } = 5000;
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Wait"/>.
    /// </summary>
    public sealed class SignalWaitResponseDto
    {
        /// <summary>
        /// Gets or sets the identifier of the observed node.
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the wait condition was satisfied before timeout.
        /// </summary>
        public bool Matched { get; set; }

        /// <summary>
        /// Gets or sets the latest snapshot of the node, if it exists.
        /// </summary>
        public SignalNodeDto? Node { get; set; }
    }

    /// <summary>
    /// Represents the request payload for starting a recording via <see cref="SignalHttpRoutes.RecordingStart"/>.
    /// </summary>
    public sealed class SignalRecordingStartRequestDto
    {
        /// <summary>
        /// Gets or sets an optional explicit recording identifier.
        /// </summary>
        public string? RecordingId { get; set; }
    }

    /// <summary>
    /// Represents the response payload returned when starting or stopping a recording.
    /// </summary>
    public sealed class SignalRecordingResponseDto
    {
        /// <summary>
        /// Gets or sets the recording identifier.
        /// </summary>
        public string RecordingId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether recording is currently active.
        /// </summary>
        public bool IsRecording { get; set; }

        /// <summary>
        /// Gets or sets the number of recorded steps.
        /// </summary>
        public int StepCount { get; set; }
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Recordings"/>.
    /// </summary>
    public sealed class SignalRecordingsResponseDto
    {
        /// <summary>
        /// Gets or sets the list of saved recording identifiers.
        /// </summary>
        public List<string> Recordings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Represents the request payload for replaying a recording via <see cref="SignalHttpRoutes.Replay"/>.
    /// </summary>
    public sealed class SignalReplayRequestDto
    {
        /// <summary>
        /// Gets or sets the optional recording identifier to replay; when omitted, the last completed recording is used.
        /// </summary>
        public string? RecordingId { get; set; }
    }

    /// <summary>
    /// Represents a single state difference detected during recording replay.
    /// </summary>
    public sealed class SignalDiffEntryDto
    {
        /// <summary>
        /// Gets or sets the state path where the difference occurred.
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the string representation of the difference kind.
        /// </summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the expected serialized value, if applicable.
        /// </summary>
        public string? Expected { get; set; }

        /// <summary>
        /// Gets or sets the actual serialized value, if applicable.
        /// </summary>
        public string? Actual { get; set; }
    }

    /// <summary>
    /// Represents the response payload returned by <see cref="SignalHttpRoutes.Replay"/>.
    /// </summary>
    public sealed class SignalReplayResponseDto
    {
        /// <summary>
        /// Gets or sets the identifier of the replayed recording.
        /// </summary>
        public string RecordingId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the string representation of the replay status.
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the number of steps completed during replay.
        /// </summary>
        public int CompletedSteps { get; set; }

        /// <summary>
        /// Gets or sets the total number of steps in the recording.
        /// </summary>
        public int TotalSteps { get; set; }

        /// <summary>
        /// Gets or sets the sequence number of the failed step, if replay failed.
        /// </summary>
        public int? FailedStepSequence { get; set; }

        /// <summary>
        /// Gets or sets the error message if replay failed.
        /// </summary>
        public string? Error { get; set; }

        /// <summary>
        /// Gets or sets the list of state differences detected after replay, if any.
        /// </summary>
        public List<SignalDiffEntryDto>? Differences { get; set; }
    }

    /// <summary>
    /// Represents a structured error payload returned by the HTTP server.
    /// </summary>
    public sealed class SignalErrorResponseDto
    {
        /// <summary>
        /// Gets or sets the machine-readable error code.
        /// </summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the human-readable error message.
        /// </summary>
        public string Error { get; set; } = string.Empty;
    }
}
