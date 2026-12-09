using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http
{
    internal readonly struct DebugHttpRouteResponse
    {
        public DebugHttpRouteResponse(int statusCode, string body, string? allowHeader = null)
        {
            StatusCode = statusCode;
            Body = body;
            AllowHeader = allowHeader;
        }

        public int StatusCode { get; }

        public string Body { get; }

        public string? AllowHeader { get; }

        public static DebugHttpRouteResponse Json<T>(int statusCode, T payload) =>
            new(statusCode, DebugHttpJson.Serialize(payload));

        public static DebugHttpRouteResponse Error(int statusCode, string code, string message) =>
            Json(statusCode, new DebugHttpErrorResponse { Code = code, Message = message });

        public static DebugHttpRouteResponse MethodNotAllowed(string allow) =>
            new(
                405,
                DebugHttpJson.Serialize(
                    new DebugHttpErrorResponse { Code = "MethodNotAllowed", Message = $"Allowed methods: {allow}" }
                ),
                allow
            );
    }

    internal sealed class DebugHttpRouter
    {
        private const int DefaultWaitTimeoutMs = 5000;
        internal const int MaxWaitTimeoutMs = 60000;

        private readonly SignalHost _host;
        private readonly Func<SignalHost>? _replayHostFactory;

        public DebugHttpRouter(SignalHost host, Func<SignalHost>? replayHostFactory = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _replayHostFactory = replayHostFactory;
        }

        public async Task<DebugHttpRouteResponse> RouteAsync(
            string method,
            string path,
            string query,
            string body,
            CancellationToken cancellationToken,
            CancellationToken shutdownToken = default
        )
        {
            var normalizedPath = NormalizePath(path);
            var queryParams = ParseQuery(query);

            if (string.Equals(normalizedPath, "/v1/health", StringComparison.Ordinal))
            {
                return RequireMethod(method, "GET", HandleHealth);
            }

            if (string.Equals(normalizedPath, "/v1/snapshot", StringComparison.Ordinal))
            {
                return RequireMethod(method, "GET", () => HandleSnapshot(queryParams));
            }

            if (string.Equals(normalizedPath, "/v1/sections", StringComparison.Ordinal))
            {
                return RequireMethod(method, "GET", HandleSections);
            }

            if (normalizedPath.StartsWith("/v1/sections/", StringComparison.Ordinal))
            {
                var sectionName = DecodeSegment(normalizedPath.Substring("/v1/sections/".Length));
                return RequireMethod(method, "GET", () => HandleSection(sectionName));
            }

            if (string.Equals(normalizedPath, "/v1/nodes", StringComparison.Ordinal))
            {
                return RequireMethod(method, "GET", () => HandleNodes(queryParams));
            }

            if (normalizedPath.StartsWith("/v1/nodes/", StringComparison.Ordinal))
            {
                var nodeId = DecodeSegment(normalizedPath.Substring("/v1/nodes/".Length));
                return RequireMethod(method, "GET", () => HandleNode(nodeId));
            }

            if (string.Equals(normalizedPath, "/v1/commands", StringComparison.Ordinal))
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    return DebugHttpRouteResponse.MethodNotAllowed("POST");
                }

                return await HandlePostCommandAsync(body, cancellationToken, shutdownToken).ConfigureAwait(false);
            }

            if (normalizedPath.StartsWith("/v1/commands/", StringComparison.Ordinal))
            {
                var remainder = normalizedPath.Substring("/v1/commands/".Length);
                if (remainder.EndsWith("/cancel", StringComparison.Ordinal))
                {
                    var commandId = DecodeSegment(remainder.Substring(0, remainder.Length - "/cancel".Length));
                    return RequireMethod(method, "POST", () => HandleCancelCommand(commandId));
                }

                var id = DecodeSegment(remainder);
                return RequireMethod(method, "GET", () => HandleGetCommand(id));
            }

            if (string.Equals(normalizedPath, "/v1/wait", StringComparison.Ordinal))
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    return DebugHttpRouteResponse.MethodNotAllowed("POST");
                }

                return await HandleWaitAsync(body, cancellationToken).ConfigureAwait(false);
            }

            if (string.Equals(normalizedPath, "/v1/recordings", StringComparison.Ordinal))
            {
                return RequireMethod(method, "GET", HandleGetRecordings);
            }

            if (string.Equals(normalizedPath, "/v1/recordings/start", StringComparison.Ordinal))
            {
                return RequireMethod(method, "POST", () => HandleStartRecording(body));
            }

            if (string.Equals(normalizedPath, "/v1/recordings/stop", StringComparison.Ordinal))
            {
                return RequireMethod(method, "POST", HandleStopRecording);
            }

            if (string.Equals(normalizedPath, "/v1/replay", StringComparison.Ordinal))
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    return DebugHttpRouteResponse.MethodNotAllowed("POST");
                }

                return await HandleReplayAsync(body, cancellationToken).ConfigureAwait(false);
            }

            return DebugHttpRouteResponse.Error(404, "NotFound", $"Route '{normalizedPath}' was not found.");
        }

        private DebugHttpRouteResponse HandleHealth() =>
            DebugHttpRouteResponse.Json(
                200,
                new DebugHealthResponse
                {
                    Status = "ok",
                    ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
                    Revision = _host.Revision,
                    SectionCount = _host.SectionCount,
                    NodeCount = _host.NodeCount,
                    PendingCommandCount = _host.PendingCommandCount,
                    IsRecording = _host.IsRecording,
                    CurrentRecordingId = _host.CurrentRecordingId,
                    LastRecordingId = _host.LastRecordingId,
                }
            );

        private DebugHttpRouteResponse HandleSnapshot(Dictionary<string, string> queryParams)
        {
            if (queryParams.TryGetValue("section", out var sectionName) && !string.IsNullOrWhiteSpace(sectionName))
            {
                var section = _host.CaptureSection(sectionName);
                if (section is null)
                {
                    return DebugHttpRouteResponse.Error(404, "SectionNotFound", $"Section '{sectionName}' not found.");
                }

                return DebugHttpRouteResponse.Json(
                    200,
                    new DebugSnapshotResponse
                    {
                        Revision = _host.Revision,
                        CapturedAtUtc = _host.TimeProvider.GetUtcNow(),
                        Sections = new[] { DebugSectionDto.FromSnapshot(section) },
                        Nodes = Array.Empty<DebugNodeDto>(),
                    }
                );
            }

            return DebugHttpRouteResponse.Json(200, DebugSnapshotResponse.FromSnapshot(_host.CaptureSnapshot()));
        }

        private DebugHttpRouteResponse HandleSections()
        {
            var sections = _host.GetSections();
            var dtos = new DebugSectionDto[sections.Count];
            for (var i = 0; i < sections.Count; i++)
            {
                dtos[i] = DebugSectionDto.FromSnapshot(sections[i]);
            }

            return DebugHttpRouteResponse.Json(
                200,
                new DebugSectionsResponse { Revision = _host.Revision, Sections = dtos }
            );
        }

        private DebugHttpRouteResponse HandleSection(string sectionName)
        {
            if (string.IsNullOrWhiteSpace(sectionName))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidSection", "Section name must not be empty.");
            }

            var section = _host.CaptureSection(sectionName);
            return section is null
                ? DebugHttpRouteResponse.Error(404, "SectionNotFound", $"Section '{sectionName}' not found.")
                : DebugHttpRouteResponse.Json(200, DebugSectionDto.FromSnapshot(section));
        }

        private DebugHttpRouteResponse HandleNodes(Dictionary<string, string> queryParams)
        {
            SignalNodeKind? kindFilter = null;
            if (queryParams.TryGetValue("kind", out var kindText) && !string.IsNullOrWhiteSpace(kindText))
            {
                if (!TryParseNodeKind(kindText, out var parsedKind))
                {
                    return DebugHttpRouteResponse.Error(400, "InvalidQuery", $"Unknown node kind '{kindText}'.");
                }

                kindFilter = parsedKind;
            }

            queryParams.TryGetValue("prefix", out var prefix);

            var enabledOnly = false;
            if (queryParams.TryGetValue("enabledOnly", out var enabledText) && !string.IsNullOrWhiteSpace(enabledText))
            {
                if (!bool.TryParse(enabledText, out enabledOnly))
                {
                    return DebugHttpRouteResponse.Error(
                        400,
                        "InvalidQuery",
                        $"Invalid boolean for enabledOnly: '{enabledText}'."
                    );
                }
            }

            var nodes = _host.GetNodes(kindFilter, prefix, enabledOnly);
            var dtos = new DebugNodeDto[nodes.Count];
            for (var i = 0; i < nodes.Count; i++)
            {
                dtos[i] = DebugNodeDto.FromSnapshot(nodes[i]);
            }

            return DebugHttpRouteResponse.Json(200, new DebugNodesResponse { Revision = _host.Revision, Nodes = dtos });
        }

        private DebugHttpRouteResponse HandleNode(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidNodeId", "Node id must not be empty.");
            }

            return _host.TryGetNode(nodeId, out var node)
                ? DebugHttpRouteResponse.Json(200, DebugNodeDto.FromSnapshot(node))
                : DebugHttpRouteResponse.Error(404, "NodeNotFound", $"Node '{nodeId}' not found.");
        }

        private async Task<DebugHttpRouteResponse> HandlePostCommandAsync(
            string body,
            CancellationToken cancellationToken,
            CancellationToken shutdownToken
        )
        {
            if (!TryDeserializeBody<DebugCommandRequest>(body, out var req, out var error))
            {
                return error;
            }

            if (string.IsNullOrWhiteSpace(req.NodeId))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidRequest", "Field 'nodeId' is required.");
            }

            if (string.IsNullOrWhiteSpace(req.Action))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidRequest", "Field 'action' is required.");
            }

            Dictionary<string, SignalValue>? arguments = null;
            if (req.Arguments is not null && req.Arguments.Count > 0)
            {
                arguments = new Dictionary<string, SignalValue>(req.Arguments.Count, StringComparer.Ordinal);
                foreach (var pair in req.Arguments)
                {
                    if (!SignalValue.TryFromJsonElement(pair.Value, out var val))
                    {
                        return DebugHttpRouteResponse.Error(
                            400,
                            "InvalidArgument",
                            $"Argument '{pair.Key}' must be a scalar JSON value."
                        );
                    }

                    arguments[pair.Key] = val;
                }
            }

            var command = new SignalCommand(req.NodeId, req.Action, arguments);
            var wait = req.Wait ?? true;

            // When wait is false, bind the queued command to server shutdown rather than the short-lived HTTP request CTS.
            var enqueueToken = wait ? cancellationToken : shutdownToken;
            var handle = _host.Enqueue(command, enqueueToken);
            if (!wait)
            {
                if (handle.Completion.IsCompleted)
                {
                    var done = await handle.Completion.ConfigureAwait(false);
                    return DebugHttpRouteResponse.Json(200, DebugCommandResponse.FromResult(done));
                }

                return DebugHttpRouteResponse.Json(
                    202,
                    DebugCommandResponse.Pending(handle.CommandId, command, _host.Revision)
                );
            }

            var completed = await handle.Completion.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return DebugHttpRouteResponse.Json(200, DebugCommandResponse.FromResult(completed));
        }

        private DebugHttpRouteResponse HandleGetCommand(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidCommandId", "Command id must not be empty.");
            }

            return _host.TryGetCommand(commandId, out var result)
                ? DebugHttpRouteResponse.Json(200, DebugCommandResponse.FromResult(result))
                : DebugHttpRouteResponse.Error(404, "CommandNotFound", $"Command '{commandId}' not found.");
        }

        private DebugHttpRouteResponse HandleCancelCommand(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidCommandId", "Command id must not be empty.");
            }

            if (!_host.TryGetCommand(commandId, out _))
            {
                return DebugHttpRouteResponse.Error(404, "CommandNotFound", $"Command '{commandId}' not found.");
            }

            var cancelled = _host.CancelCommand(commandId);
            return DebugHttpRouteResponse.Json(
                200,
                new DebugCancelCommandResponse { CommandId = commandId, Cancelled = cancelled }
            );
        }

        private async Task<DebugHttpRouteResponse> HandleWaitAsync(string body, CancellationToken cancellationToken)
        {
            if (!TryDeserializeBody<DebugWaitRequest>(body, out var req, out var error))
            {
                return error;
            }

            if (string.IsNullOrWhiteSpace(req.NodeId))
            {
                return DebugHttpRouteResponse.Error(400, "InvalidRequest", "Field 'nodeId' is required.");
            }

            SignalValue? expectedValue = null;
            if (req.Value is { ValueKind: not JsonValueKind.Undefined } element)
            {
                if (!SignalValue.TryFromJsonElement(element, out var parsed))
                {
                    return DebugHttpRouteResponse.Error(
                        400,
                        "InvalidRequest",
                        "Field 'value' must be a scalar JSON value."
                    );
                }

                expectedValue = parsed;
            }

            var timeoutMs = req.TimeoutMs ?? DefaultWaitTimeoutMs;
            if (timeoutMs < 0 || timeoutMs > MaxWaitTimeoutMs)
            {
                return DebugHttpRouteResponse.Error(
                    400,
                    "InvalidRequest",
                    $"Field 'timeoutMs' must be between 0 and {MaxWaitTimeoutMs}."
                );
            }

            var matched = await _host
                .WaitForNodeAsync(
                    req.NodeId,
                    expectedValue,
                    req.Enabled,
                    TimeSpan.FromMilliseconds(timeoutMs),
                    cancellationToken
                )
                .ConfigureAwait(false);

            _host.TryGetNode(req.NodeId, out var node);
            return DebugHttpRouteResponse.Json(
                200,
                new DebugWaitResponse
                {
                    Matched = matched,
                    Revision = _host.Revision,
                    Node = node is null ? null : DebugNodeDto.FromSnapshot(node),
                }
            );
        }

        private DebugHttpRouteResponse HandleGetRecordings()
        {
            var ids = _host.RecordingStore?.ListIds() ?? Array.Empty<string>();
            return DebugHttpRouteResponse.Json(
                200,
                new DebugRecordingsResponse
                {
                    IsRecording = _host.IsRecording,
                    CurrentRecordingId = _host.CurrentRecordingId,
                    LastRecordingId = _host.LastRecordingId,
                    RecordingIds = ids,
                }
            );
        }

        private DebugHttpRouteResponse HandleStartRecording(string body)
        {
            string? recordingId = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                if (!TryDeserializeBody<DebugRecordingStartRequest>(body, out var req, out var error))
                {
                    return error;
                }

                recordingId = req.RecordingId;
            }

            try
            {
                var id = _host.StartRecording(recordingId);
                return DebugHttpRouteResponse.Json(
                    200,
                    new DebugRecordingStartResponse { RecordingId = id, IsRecording = true }
                );
            }
            catch (InvalidOperationException ex)
            {
                return DebugHttpRouteResponse.Error(409, "AlreadyRecording", ex.Message);
            }
            catch (ArgumentException ex)
            {
                return DebugHttpRouteResponse.Error(400, "InvalidRequest", ex.Message);
            }
        }

        private DebugHttpRouteResponse HandleStopRecording()
        {
            try
            {
                var recording = _host.StopRecording();
                return DebugHttpRouteResponse.Json(
                    200,
                    new DebugRecordingStopResponse
                    {
                        RecordingId = recording.Id,
                        StepCount = recording.Steps.Count,
                        StartedAtUtc = recording.StartedAtUtc,
                        EndedAtUtc = recording.EndedAtUtc,
                    }
                );
            }
            catch (InvalidOperationException ex)
            {
                return DebugHttpRouteResponse.Error(409, "NotRecording", ex.Message);
            }
        }

        private async Task<DebugHttpRouteResponse> HandleReplayAsync(string body, CancellationToken cancellationToken)
        {
            var req = new DebugReplayRequest();
            if (!string.IsNullOrWhiteSpace(body))
            {
                if (!TryDeserializeBody<DebugReplayRequest>(body, out var parsed, out var error))
                {
                    return error;
                }

                req = parsed;
            }

            var store = _host.RecordingStore;
            if (store is null)
            {
                return DebugHttpRouteResponse.Error(400, "NoRecordingStore", "No recording store is configured.");
            }

            var id = string.IsNullOrWhiteSpace(req.RecordingId) ? _host.LastRecordingId : req.RecordingId;
            if (string.IsNullOrWhiteSpace(id) || !store.TryGet(id!, out var recording))
            {
                return DebugHttpRouteResponse.Error(404, "RecordingNotFound", $"Recording '{id}' not found.");
            }

            var targetHost = _replayHostFactory is not null ? _replayHostFactory() : _host;
            var ownsTarget = !ReferenceEquals(targetHost, _host);
            if (!ownsTarget && _host.IsRecording)
            {
                return DebugHttpRouteResponse.Error(
                    409,
                    "AlreadyRecording",
                    "Cannot replay into the host while a recording session is active."
                );
            }
            try
            {
                var result = await SignalReplayer
                    .ReplayAsync(
                        targetHost,
                        recording,
                        new SignalReplayOptions
                        {
                            StopOnFailure = req.StopOnFailure,
                            CompareFinalSnapshot = req.CompareFinalSnapshot,
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return DebugHttpRouteResponse.Json(200, DebugReplayResponse.FromResult(result));
            }
            finally
            {
                if (ownsTarget)
                {
                    targetHost.Dispose();
                }
            }
        }

        private static DebugHttpRouteResponse RequireMethod(
            string actualMethod,
            string allowedMethod,
            Func<DebugHttpRouteResponse> handler
        )
        {
            if (!string.Equals(actualMethod, allowedMethod, StringComparison.OrdinalIgnoreCase))
            {
                return DebugHttpRouteResponse.MethodNotAllowed(allowedMethod);
            }

            return handler();
        }

        private static bool TryDeserializeBody<T>(string body, out T value, out DebugHttpRouteResponse error)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                value = null!;
                error = DebugHttpRouteResponse.Error(400, "EmptyBody", "Request body is required.");
                return false;
            }

            try
            {
                var parsed = DebugHttpJson.Deserialize<T>(body);
                if (parsed is null)
                {
                    value = null!;
                    error = DebugHttpRouteResponse.Error(400, "InvalidJson", "Request body deserialized to null.");
                    return false;
                }

                value = parsed;
                error = default;
                return true;
            }
            catch (JsonException ex)
            {
                value = null!;
                error = DebugHttpRouteResponse.Error(400, "InvalidJson", ex.Message);
                return false;
            }
        }

        private static bool TryParseNodeKind(string text, out SignalNodeKind kind)
        {
            // Reject numeric strings such as "999" that Enum.TryParse would otherwise accept.
            if (int.TryParse(text, out _))
            {
                kind = default;
                return false;
            }

#if NET5_0_OR_GREATER
            return Enum.TryParse(text, ignoreCase: true, out kind) && Enum.IsDefined(kind);
#else
            return Enum.TryParse(text, ignoreCase: true, out kind) && Enum.IsDefined(typeof(SignalNodeKind), kind);
#endif
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return "/";
            }

            return path.Length > 1 && path[path.Length - 1] == '/' ? path.Substring(0, path.Length - 1) : path;
        }

        private static string DecodeSegment(string segment)
        {
            try
            {
                return Uri.UnescapeDataString(segment);
            }
            catch (UriFormatException)
            {
                return segment;
            }
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query))
            {
                return result;
            }

            var span = query[0] == '?' ? query.Substring(1) : query;
            if (string.IsNullOrEmpty(span))
            {
                return result;
            }

            var parts = span.Split('&');
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (string.IsNullOrEmpty(part))
                {
                    continue;
                }

                var eq = part.IndexOf('=');
                if (eq < 0)
                {
                    result[DecodeSegment(part)] = string.Empty;
                }
                else
                {
                    var key = DecodeSegment(part.Substring(0, eq));
                    var val = DecodeSegment(part.Substring(eq + 1));
                    result[key] = val;
                }
            }

            return result;
        }
    }
}
