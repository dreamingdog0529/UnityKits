using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter.Http
{
    public sealed class SignalHttpServerBuilder
    {
        public const string DefaultBindAddress = "http://127.0.0.1:0/";
        public const int DefaultMaxQueuedRequests = 64;
        public const int DefaultMaxRequestBodyBytes = 1024 * 1024;
        public const int DefaultMaxRequestsPerStep = 16;
        public const int DefaultRequestTimeoutSeconds = 15;

        private readonly SignalHost _host;
        private string _bindAddress = DefaultBindAddress;
        private string? _connectionFilePath;
        private int _maxQueuedRequests = DefaultMaxQueuedRequests;
        private int _maxRequestBodyBytes = DefaultMaxRequestBodyBytes;
        private int _maxRequestsPerStep = DefaultMaxRequestsPerStep;
        private TimeSpan _requestTimeout = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);
        private Func<SignalHost>? _replayHostFactory;
        private SignalReplayOptions? _replayOptions;

        internal SignalHttpServerBuilder(SignalHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public SignalHttpServerBuilder WithBindAddress(string bindAddress)
        {
            SignalHttpServer.ValidateLoopbackBindAddress(bindAddress);
            _bindAddress = bindAddress;
            return this;
        }

        public SignalHttpServerBuilder WithConnectionFile(string? path)
        {
            _connectionFilePath = path;
            return this;
        }

        public SignalHttpServerBuilder WithMaxQueuedRequests(int maxQueuedRequests)
        {
            if (maxQueuedRequests < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueuedRequests), "MaxQueuedRequests must be positive.");
            }

            _maxQueuedRequests = maxQueuedRequests;
            return this;
        }

        public SignalHttpServerBuilder WithMaxRequestBodyBytes(int maxRequestBodyBytes)
        {
            if (maxRequestBodyBytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestBodyBytes),
                    "MaxRequestBodyBytes must be positive."
                );
            }

            _maxRequestBodyBytes = maxRequestBodyBytes;
            return this;
        }

        public SignalHttpServerBuilder WithMaxRequestsPerStep(int maxRequestsPerStep)
        {
            if (maxRequestsPerStep < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestsPerStep),
                    "MaxRequestsPerStep must be positive."
                );
            }

            _maxRequestsPerStep = maxRequestsPerStep;
            return this;
        }

        public SignalHttpServerBuilder WithRequestTimeout(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "RequestTimeout must be positive.");
            }

            _requestTimeout = timeout;
            return this;
        }

        public SignalHttpServerBuilder WithReplayHostFactory(
            Func<SignalHost>? hostFactory,
            SignalReplayOptions? replayOptions = null
        )
        {
            _replayHostFactory = hostFactory;
            _replayOptions = replayOptions;
            return this;
        }

        public SignalHttpServer Build() =>
            new SignalHttpServer(
                _host,
                _bindAddress,
                _connectionFilePath,
                _maxQueuedRequests,
                _maxRequestBodyBytes,
                _maxRequestsPerStep,
                _requestTimeout,
                _replayHostFactory,
                _replayOptions
            );
    }

    public sealed class SignalHttpServer : IDisposable
    {
        private const int TokenByteCount = 32;
        private const int MaxPortRetryCount = 8;
        private const int StreamReadChunkBytes = 4096;
        private const int MaxConcurrentConnections = 64;

        private sealed class ServerResponse
        {
            internal ServerResponse(int statusCode, string body)
            {
                StatusCode = statusCode;
                Body = body;
            }

            internal int StatusCode { get; }

            internal string Body { get; }

            internal static ServerResponse Json<T>(int statusCode, T payload) =>
                new ServerResponse(statusCode, JsonSerializer.Serialize(payload, SignalHttpJson.Options));

            internal static ServerResponse Error(int statusCode, string code, string message) =>
                Json(statusCode, new SignalErrorResponseDto { Code = code, Error = message });
        }

        private sealed class PendingRequest : IDisposable
        {
            private readonly TaskCompletionSource<ServerResponse> _completion =
                new TaskCompletionSource<ServerResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private volatile bool _cancelled;

            internal PendingRequest(string method, string path, string query, string body)
            {
                Method = method;
                Path = path;
                Query = query;
                Body = body;
            }

            internal string Method { get; }

            internal string Path { get; }

            internal string Query { get; }

            internal string Body { get; }

            internal Func<ServerResponse?>? DeferredCheck { get; set; }

            internal Task<ServerResponse> Completion => _completion.Task;

            internal CancellationToken CancellationToken => _cts.Token;

            internal bool IsCancelled => _cancelled;

            internal void Cancel()
            {
                _cancelled = true;
                try
                {
                    _cts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }

            internal void Complete(ServerResponse response) => _completion.TrySetResult(response);

            public void Dispose() => _cts.Dispose();
        }

        private readonly SignalHost _host;
        private readonly string _bindAddress;
        private readonly string? _connectionFilePath;
        private readonly int _maxQueuedRequests;
        private readonly int _maxRequestBodyBytes;
        private readonly int _maxRequestsPerStep;
        private readonly TimeSpan _requestTimeout;
        private readonly Func<SignalHost>? _replayHostFactory;
        private readonly SignalReplayOptions? _replayOptions;

        private readonly ConcurrentQueue<PendingRequest> _queue = new ConcurrentQueue<PendingRequest>();
        private readonly List<PendingRequest> _deferred = new List<PendingRequest>();
        private readonly object _deferredLock = new object();
        private readonly SemaphoreSlim _connectionSemaphore = new SemaphoreSlim(
            MaxConcurrentConnections,
            MaxConcurrentConnections
        );

        private HttpListener? _listener;
        private CancellationTokenSource? _cancellation;
        private Task? _acceptLoop;
        private Uri? _endpoint;
        private string _token = string.Empty;
        private byte[] _tokenBytes = Array.Empty<byte>();
        private string? _writtenConnectionFile;
        private int _queuedCount;
        private bool _started;
        private bool _disposed;

        public SignalHttpServer(SignalHost host)
            : this(
                host,
                SignalHttpServerBuilder.DefaultBindAddress,
                null,
                SignalHttpServerBuilder.DefaultMaxQueuedRequests,
                SignalHttpServerBuilder.DefaultMaxRequestBodyBytes,
                SignalHttpServerBuilder.DefaultMaxRequestsPerStep,
                TimeSpan.FromSeconds(SignalHttpServerBuilder.DefaultRequestTimeoutSeconds),
                null,
                null
            ) { }

        internal SignalHttpServer(
            SignalHost host,
            string bindAddress,
            string? connectionFilePath,
            int maxQueuedRequests,
            int maxRequestBodyBytes,
            int maxRequestsPerStep,
            TimeSpan requestTimeout,
            Func<SignalHost>? replayHostFactory,
            SignalReplayOptions? replayOptions
        )
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _bindAddress = bindAddress;
            _connectionFilePath = connectionFilePath;
            _maxQueuedRequests = maxQueuedRequests;
            _maxRequestBodyBytes = maxRequestBodyBytes;
            _maxRequestsPerStep = maxRequestsPerStep;
            _requestTimeout = requestTimeout;
            _replayHostFactory = replayHostFactory;
            _replayOptions = replayOptions;
        }

        public static SignalHttpServerBuilder Create(SignalHost host) => new SignalHttpServerBuilder(host);

        public Uri Endpoint =>
            _endpoint ?? throw new InvalidOperationException("The HTTP server has not been started.");

        public string Token =>
            _started ? _token : throw new InvalidOperationException("The HTTP server has not been started.");

        public string? ConnectionFilePath => _writtenConnectionFile;

        public bool IsStarted => _started && !_disposed;

        public SignalHttpServer Start()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalHttpServer));
            }

            if (_started)
            {
                throw new InvalidOperationException("The HTTP server has already been started.");
            }

            _token = GenerateToken();
            _tokenBytes = Encoding.UTF8.GetBytes("Bearer " + _token);
            (_listener, _endpoint) = StartListener(_bindAddress);
            _cancellation = new CancellationTokenSource();
            _started = true;

            try
            {
                if (!string.IsNullOrWhiteSpace(_connectionFilePath))
                {
                    var info = new SignalConnectionInfo
                    {
                        ProtocolVersion = SignalConnectionFile.CurrentProtocolVersion,
                        ProcessId = Process.GetCurrentProcess().Id,
                        Url = _endpoint.ToString(),
                        Port = _endpoint.Port,
                        Token = _token,
                        StartedAtUtc = DateTimeOffset.UtcNow,
                    };
                    SignalConnectionFile.Write(_connectionFilePath!, info);
                    _writtenConnectionFile = Path.GetFullPath(_connectionFilePath!);
                }

                _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cancellation.Token));
                return this;
            }
            catch
            {
                _started = false;
                _endpoint = null;
                _token = string.Empty;
                _tokenBytes = Array.Empty<byte>();
                _writtenConnectionFile = null;

                if (_listener is not null)
                {
                    try
                    {
                        _listener.Close();
                    }
                    catch (ObjectDisposedException) { }
                    catch (HttpListenerException) { }

                    _listener = null;
                }

                _cancellation?.Dispose();
                _cancellation = null;
                throw;
            }
        }

        public int ProcessPendingRequests(int? maxCount = null)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalHttpServer));
            }

            if (!_started)
            {
                return 0;
            }

            var limit = maxCount ?? _maxRequestsPerStep;
            if (limit < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), "maxCount must be at least 1.");
            }

            var processed = 0;

            lock (_deferredLock)
            {
                for (var i = _deferred.Count - 1; i >= 0 && processed < limit; i--)
                {
                    var pending = _deferred[i];
                    if (pending.IsCancelled)
                    {
                        pending.Dispose();
                        _deferred.RemoveAt(i);
                        continue;
                    }

                    ServerResponse? response;
                    try
                    {
                        response = pending.DeferredCheck?.Invoke();
                    }
                    catch (Exception exception)
                        when (exception is FormatException
                            || exception is ArgumentException
                            || exception is JsonException
                        )
                    {
                        response = ServerResponse.Error(400, "InvalidRequest", exception.Message);
                    }
                    catch (Exception exception)
                    {
                        response = ServerResponse.Error(500, "InternalError", exception.Message);
                    }

                    if (response is not null)
                    {
                        pending.Complete(response);
                        pending.Dispose();
                        _deferred.RemoveAt(i);
                        processed++;
                    }
                }
            }

            while (processed < limit && _queue.TryDequeue(out var request))
            {
                Interlocked.Decrement(ref _queuedCount);
                if (request.IsCancelled)
                {
                    request.Dispose();
                    continue;
                }

                ServerResponse? immediate;
                try
                {
                    immediate = HandleRequest(request);
                }
                catch (Exception exception)
                    when (exception is FormatException || exception is ArgumentException || exception is JsonException)
                {
                    immediate = ServerResponse.Error(400, "InvalidRequest", exception.Message);
                }
                catch (Exception exception)
                {
                    immediate = ServerResponse.Error(500, "InternalError", exception.Message);
                }

                if (immediate is not null)
                {
                    request.Complete(immediate);
                    request.Dispose();
                }
                else
                {
                    lock (_deferredLock)
                    {
                        if (_disposed)
                        {
                            request.Complete(
                                ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down.")
                            );
                            request.Dispose();
                        }
                        else
                        {
                            _deferred.Add(request);
                        }
                    }
                }

                processed++;
            }

            return processed;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cancellation?.Cancel();

            if (_listener is not null)
            {
                try
                {
                    _listener.Stop();
                    _listener.Close();
                }
                catch (ObjectDisposedException) { }
                catch (HttpListenerException) { }

                _listener = null;
            }

            while (_queue.TryDequeue(out var queued))
            {
                Interlocked.Decrement(ref _queuedCount);
                queued.Cancel();
                queued.Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
                queued.Dispose();
            }

            lock (_deferredLock)
            {
                for (var i = 0; i < _deferred.Count; i++)
                {
                    _deferred[i].Cancel();
                    _deferred[i]
                        .Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
                    _deferred[i].Dispose();
                }

                _deferred.Clear();
            }

            if (_writtenConnectionFile is not null)
            {
                SignalConnectionFile.Delete(_writtenConnectionFile);
                _writtenConnectionFile = null;
            }

            if (_acceptLoop is not null)
            {
                try
                {
                    _acceptLoop.Wait(TimeSpan.FromSeconds(1));
                }
                catch (AggregateException) { }

                _acceptLoop = null;
            }

            _cancellation?.Dispose();
            _cancellation = null;
            _connectionSemaphore.Dispose();
        }

        private ServerResponse? HandleRequest(PendingRequest request)
        {
            var method = request.Method;
            var path = request.Path;

            if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(path, SignalHttpRoutes.Status, StringComparison.Ordinal))
                {
                    return HandleStatus();
                }

                if (string.Equals(path, SignalHttpRoutes.Nodes, StringComparison.Ordinal))
                {
                    return HandleListNodes(request.Query);
                }

                if (path.StartsWith(SignalHttpRoutes.Nodes + "/", StringComparison.Ordinal))
                {
                    var nodeId = Uri.UnescapeDataString(path.Substring(SignalHttpRoutes.Nodes.Length + 1));
                    return HandleGetNode(nodeId);
                }

                if (string.Equals(path, SignalHttpRoutes.Snapshot, StringComparison.Ordinal))
                {
                    return HandleSnapshot();
                }

                if (path.StartsWith(SignalHttpRoutes.Commands + "/", StringComparison.Ordinal))
                {
                    var commandId = Uri.UnescapeDataString(path.Substring(SignalHttpRoutes.Commands.Length + 1));
                    return HandleGetCommand(commandId);
                }

                if (string.Equals(path, SignalHttpRoutes.Recordings, StringComparison.Ordinal))
                {
                    return HandleListRecordings();
                }
            }
            else if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(path, SignalHttpRoutes.Commands, StringComparison.Ordinal))
                {
                    return HandleCommand(request);
                }

                if (
                    path.StartsWith(SignalHttpRoutes.Commands + "/", StringComparison.Ordinal)
                    && path.EndsWith("/cancel", StringComparison.Ordinal)
                )
                {
                    var start = SignalHttpRoutes.Commands.Length + 1;
                    var length = path.Length - start - "/cancel".Length;
                    if (length > 0)
                    {
                        var commandId = Uri.UnescapeDataString(path.Substring(start, length));
                        return HandleCancelCommand(commandId);
                    }
                }

                if (string.Equals(path, SignalHttpRoutes.Wait, StringComparison.Ordinal))
                {
                    return HandleWait(request);
                }

                if (string.Equals(path, SignalHttpRoutes.RecordingStart, StringComparison.Ordinal))
                {
                    return HandleRecordingStart(request);
                }

                if (string.Equals(path, SignalHttpRoutes.RecordingStop, StringComparison.Ordinal))
                {
                    return HandleRecordingStop();
                }

                if (string.Equals(path, SignalHttpRoutes.Replay, StringComparison.Ordinal))
                {
                    return HandleReplay(request);
                }
            }

            return ServerResponse.Error(404, "NotFound", "Unknown endpoint: " + method + " " + path);
        }

        private ServerResponse HandleStatus() =>
            ServerResponse.Json(
                200,
                new SignalStatusDto
                {
                    ProtocolVersion = SignalConnectionFile.CurrentProtocolVersion,
                    Revision = _host.Revision,
                    NodeCount = _host.NodeCount,
                    PendingCommandCount = _host.PendingCommandCount,
                    IsRecording = _host.IsRecording,
                    CurrentRecordingId = _host.CurrentRecordingId,
                    LastRecordingId = _host.LastRecordingId,
                }
            );

        private ServerResponse HandleListNodes(string query)
        {
            SignalNodeKind? kindFilter = null;
            string? prefixFilter = null;
            var enabledOnly = false;

            if (!string.IsNullOrEmpty(query))
            {
                var trimmed = query[0] == '?' ? query.Substring(1) : query;
                var pairs = trimmed.Split('&');
                for (var i = 0; i < pairs.Length; i++)
                {
                    var pair = pairs[i];
                    if (pair.Length == 0)
                    {
                        continue;
                    }

                    var eq = pair.IndexOf('=', StringComparison.Ordinal);
                    var key = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(0, eq)) : Uri.UnescapeDataString(pair);
                    var val = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(eq + 1)) : string.Empty;

                    if (
                        string.Equals(key, "kind", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(val)
                    )
                    {
                        if (!Enum.TryParse<SignalNodeKind>(val, ignoreCase: true, out var parsedKind))
                        {
                            return ServerResponse.Error(400, "InvalidQuery", "Unknown node kind: " + val);
                        }

                        kindFilter = parsedKind;
                    }
                    else if (
                        string.Equals(key, "prefix", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(val)
                    )
                    {
                        prefixFilter = val;
                    }
                    else if (
                        string.Equals(key, "enabledOnly", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(val)
                    )
                    {
                        if (!bool.TryParse(val, out var parsedEnabled))
                        {
                            return ServerResponse.Error(400, "InvalidQuery", "Invalid boolean for enabledOnly: " + val);
                        }

                        enabledOnly = parsedEnabled;
                    }
                }
            }

            var nodes = _host.GetNodes(kindFilter, prefixFilter, enabledOnly);
            var dto = new SignalNodesResponseDto();
            for (var i = 0; i < nodes.Count; i++)
            {
                dto.Nodes.Add(ToNodeDto(nodes[i]));
            }

            return ServerResponse.Json(200, dto);
        }

        private ServerResponse HandleGetNode(string nodeId)
        {
            if (!_host.TryGetNode(nodeId, out var node) || node is null)
            {
                return ServerResponse.Error(404, "NodeNotFound", "Node not found: " + nodeId);
            }

            return ServerResponse.Json(200, ToNodeDto(node));
        }

        private ServerResponse HandleSnapshot()
        {
            var snapshot = _host.CaptureSnapshot();
            var dto = new SignalSnapshotResponseDto
            {
                Revision = snapshot.Revision,
                CapturedAtUtc = snapshot.CapturedAtUtc,
                Digest = snapshot.Digest,
            };

            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                dto.Nodes.Add(ToNodeDto(snapshot.Nodes[i]));
            }

            if (snapshot.States.Count > 0)
            {
                dto.States = new Dictionary<string, Dictionary<string, SignalValue>>(
                    snapshot.States.Count,
                    StringComparer.Ordinal
                );
                foreach (var source in snapshot.States)
                {
                    dto.States[source.Key] = new Dictionary<string, SignalValue>(source.Value, StringComparer.Ordinal);
                }
            }

            return ServerResponse.Json(200, dto);
        }

        private ServerResponse HandleGetCommand(string commandId)
        {
            if (!_host.TryGetCommand(commandId, out var result) || result is null)
            {
                return ServerResponse.Error(404, "CommandNotFound", "Command not found: " + commandId);
            }

            return ServerResponse.Json(200, ToCommandDto(result));
        }

        private ServerResponse HandleCancelCommand(string commandId)
        {
            var cancelled = _host.CancelCommand(commandId);
            return ServerResponse.Json(
                200,
                new SignalCancelCommandResponseDto { CommandId = commandId, Cancelled = cancelled }
            );
        }

        private ServerResponse? HandleCommand(PendingRequest request)
        {
            SignalCommandRequestDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<SignalCommandRequestDto>(request.Body, SignalHttpJson.Options);
            }
            catch (JsonException exception)
            {
                return ServerResponse.Error(400, "InvalidJson", exception.Message);
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.NodeId) || string.IsNullOrWhiteSpace(dto.Action))
            {
                return ServerResponse.Error(400, "InvalidCommand", "Both nodeId and action are required.");
            }

            SignalCommand command;
            try
            {
                command = new SignalCommand(dto.NodeId, dto.Action, dto.Arguments, dto.CorrelationId);
            }
            catch (ArgumentException exception)
            {
                return ServerResponse.Error(400, "InvalidCommand", exception.Message);
            }

            var handle = _host.Enqueue(command);
            if (!dto.WaitForCompletion)
            {
                if (handle.Completion.IsCompleted)
                {
                    var result = handle.Completion.GetAwaiter().GetResult();
                    var statusCode =
                        result.Status == SignalStatus.Rejected
                        && string.Equals(result.ErrorCode, "QueueFull", StringComparison.Ordinal)
                            ? 503
                            : 200;
                    return ServerResponse.Json(statusCode, ToCommandDto(result));
                }

                return ServerResponse.Json(
                    202,
                    new SignalCommandResponseDto
                    {
                        CommandId = handle.CommandId,
                        NodeId = command.NodeId,
                        Action = command.Action,
                        Status = SignalStatus.Pending.ToString(),
                    }
                );
            }

            if (handle.Completion.IsCompleted)
            {
                return ServerResponse.Json(200, ToCommandDto(handle.Completion.GetAwaiter().GetResult()));
            }

            request.DeferredCheck = () =>
            {
                if (!handle.Completion.IsCompleted)
                {
                    return null;
                }

                return ServerResponse.Json(200, ToCommandDto(handle.Completion.GetAwaiter().GetResult()));
            };
            return null;
        }

        private ServerResponse? HandleWait(PendingRequest request)
        {
            SignalWaitRequestDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<SignalWaitRequestDto>(request.Body, SignalHttpJson.Options);
            }
            catch (JsonException exception)
            {
                return ServerResponse.Error(400, "InvalidJson", exception.Message);
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.NodeId))
            {
                return ServerResponse.Error(400, "InvalidWait", "nodeId is required.");
            }

            if (dto.TimeoutMs < 0)
            {
                return ServerResponse.Error(400, "InvalidWait", "timeoutMs must be non-negative.");
            }

            SignalValue? expectedValue = dto.HasExpectedValue ? dto.ExpectedValue : null;
            var requestedTimeout = TimeSpan.FromMilliseconds(dto.TimeoutMs);
            var effectiveTimeout = requestedTimeout > _requestTimeout ? _requestTimeout : requestedTimeout;
            var waitTask = _host.WaitForNodeAsync(
                dto.NodeId,
                effectiveTimeout,
                expectedValue,
                dto.ExpectedEnabled,
                request.CancellationToken
            );
            if (waitTask.IsCompleted)
            {
                return BuildWaitResponse(dto.NodeId, waitTask);
            }

            request.DeferredCheck = () =>
            {
                if (!waitTask.IsCompleted)
                {
                    return null;
                }

                return BuildWaitResponse(dto.NodeId, waitTask);
            };
            return null;
        }

        private ServerResponse BuildWaitResponse(string nodeId, Task<bool> waitTask)
        {
            if (waitTask.IsCanceled)
            {
                return ServerResponse.Error(408, "RequestTimeout", "Wait was cancelled.");
            }

            var matched = waitTask.GetAwaiter().GetResult();
            _host.TryGetNode(nodeId, out var node);
            var response = new SignalWaitResponseDto
            {
                NodeId = nodeId,
                Matched = matched,
                Node = node is null ? null : ToNodeDto(node),
            };
            return ServerResponse.Json(matched ? 200 : 408, response);
        }

        private ServerResponse HandleRecordingStart(PendingRequest request)
        {
            string? recordingId = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<SignalRecordingStartRequestDto>(
                        request.Body,
                        SignalHttpJson.Options
                    );
                    recordingId = dto?.RecordingId;
                }
                catch (JsonException exception)
                {
                    return ServerResponse.Error(400, "InvalidJson", exception.Message);
                }
            }

            try
            {
                var id = _host.StartRecording(recordingId);
                return ServerResponse.Json(
                    200,
                    new SignalRecordingResponseDto { RecordingId = id, IsRecording = true }
                );
            }
            catch (InvalidOperationException exception)
            {
                return ServerResponse.Error(409, "RecordingAlreadyActive", exception.Message);
            }
        }

        private ServerResponse HandleRecordingStop()
        {
            try
            {
                var recording = _host.StopRecording();
                return ServerResponse.Json(
                    200,
                    new SignalRecordingResponseDto
                    {
                        RecordingId = recording.Id,
                        IsRecording = false,
                        StepCount = recording.Steps.Count,
                    }
                );
            }
            catch (InvalidOperationException exception)
            {
                return ServerResponse.Error(409, "NotRecording", exception.Message);
            }
        }

        private ServerResponse HandleListRecordings()
        {
            var store = _host.RecordingStore;
            var ids = store is null ? Array.Empty<string>() : store.ListIds();
            return ServerResponse.Json(200, new SignalRecordingsResponseDto { Recordings = new List<string>(ids) });
        }

        private ServerResponse? HandleReplay(PendingRequest request)
        {
            var store = _host.RecordingStore;
            if (store is null || _replayHostFactory is null)
            {
                return ServerResponse.Error(
                    501,
                    "ReplayNotConfigured",
                    "This server does not have a recording store and replay host factory configured."
                );
            }

            string? recordingId = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<SignalReplayRequestDto>(request.Body, SignalHttpJson.Options);
                    recordingId = dto?.RecordingId;
                }
                catch (JsonException exception)
                {
                    return ServerResponse.Error(400, "InvalidJson", exception.Message);
                }
            }

            var targetId = string.IsNullOrWhiteSpace(recordingId) ? _host.LastRecordingId : recordingId;
            if (string.IsNullOrWhiteSpace(targetId))
            {
                return ServerResponse.Error(
                    400,
                    "MissingRecording",
                    "No recording id was specified and no recording has completed on this host."
                );
            }

            var replayTask = SignalReplayer.ReplayAsync(
                store,
                targetId!,
                _replayHostFactory,
                _replayOptions,
                request.CancellationToken
            );
            if (replayTask.IsCompleted)
            {
                return BuildReplayResponse(replayTask);
            }

            request.DeferredCheck = () =>
            {
                if (!replayTask.IsCompleted)
                {
                    return null;
                }

                return BuildReplayResponse(replayTask);
            };
            return null;
        }

        private static ServerResponse BuildReplayResponse(Task<SignalReplayResult> replayTask)
        {
            if (replayTask.IsCanceled)
            {
                return ServerResponse.Error(408, "RequestTimeout", "Replay was cancelled.");
            }

            if (replayTask.IsFaulted)
            {
                var exception = replayTask.Exception?.GetBaseException() ?? replayTask.Exception!;
                if (
                    exception is ArgumentException
                    || exception is FormatException
                    || exception is JsonException
                    || exception is InvalidDataException
                )
                {
                    return ServerResponse.Error(400, "InvalidReplay", exception.Message);
                }

                if (exception is InvalidOperationException)
                {
                    return ServerResponse.Error(409, "ReplayFailed", exception.Message);
                }

                return ServerResponse.Error(500, "ReplayError", exception.Message);
            }

            var result = replayTask.GetAwaiter().GetResult();
            var response = new SignalReplayResponseDto
            {
                RecordingId = result.RecordingId,
                Status = result.Status.ToString(),
                CompletedSteps = result.CompletedSteps,
                TotalSteps = result.TotalSteps,
                FailedStepSequence = result.FailedStepSequence,
                Error = result.Error,
            };

            if (result.Differences.Count > 0)
            {
                response.Differences = new List<SignalDiffEntryDto>(result.Differences.Count);
                for (var i = 0; i < result.Differences.Count; i++)
                {
                    var diff = result.Differences[i];
                    response.Differences.Add(
                        new SignalDiffEntryDto
                        {
                            Path = diff.Path,
                            Kind = diff.Kind.ToString(),
                            Expected = diff.Expected,
                            Actual = diff.Actual,
                        }
                    );
                }
            }

            return ServerResponse.Json(result.IsMatch ? 200 : 409, response);
        }

        private static SignalNodeDto ToNodeDto(SignalNodeSnapshot node)
        {
            var dto = new SignalNodeDto
            {
                Id = node.Id,
                Kind = node.Kind.ToString(),
                IsEnabled = node.IsEnabled,
                Value = node.Value,
                Label = node.Label,
                ParentId = node.ParentId,
                Actions = new List<string>(node.Actions),
            };

            if (node.Attributes.Count > 0)
            {
                dto.Attributes = new Dictionary<string, SignalValue>(node.Attributes, StringComparer.Ordinal);
            }

            if (node.Range is not null)
            {
                dto.Range = new SignalRangeDto
                {
                    Min = node.Range.Min,
                    Max = node.Range.Max,
                    Step = node.Range.Step,
                };
            }

            if (node.Options is not null)
            {
                dto.Options = new List<string>(node.Options.Items);
            }

            return dto;
        }

        private static SignalCommandResponseDto ToCommandDto(SignalCommandResult result) =>
            new SignalCommandResponseDto
            {
                CommandId = result.CommandId,
                NodeId = result.Command.NodeId,
                Action = result.Command.Action,
                Status = result.Status.ToString(),
                ErrorCode = result.ErrorCode,
                ErrorMessage = result.ErrorMessage,
            };

        private async Task AcceptLoopAsync(HttpListener listener, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    await _connectionSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                try
                {
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (HttpListenerException)
                {
                    ReleaseConnectionSemaphore();
                    break;
                }
                catch (ObjectDisposedException)
                {
                    ReleaseConnectionSemaphore();
                    break;
                }
                catch
                {
                    ReleaseConnectionSemaphore();
                    throw;
                }

                _ = Task.Run(() => HandleHttpContextAsync(context, cancellationToken), CancellationToken.None);
            }
        }

        private void ReleaseConnectionSemaphore()
        {
            try
            {
                _connectionSemaphore.Release();
            }
            catch (ObjectDisposedException) { }
        }

        private async Task HandleHttpContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            var responseCompleted = false;
            try
            {
                if (!string.IsNullOrEmpty(context.Request.Headers["Origin"]))
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(403, "OriginRejected", "Cross-origin requests are not allowed.")
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (!IsAuthorized(context.Request.Headers["Authorization"]))
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(401, "Unauthorized", "Missing or invalid Bearer token.")
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(_requestTimeout);

                bool bodyOk;
                string body;
                try
                {
                    (bodyOk, body) = await TryReadBodyAsync(context.Request, _maxRequestBodyBytes, timeoutCts.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(408, "RequestTimeout", "Timed out reading the request body.")
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (!bodyOk)
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(413, "PayloadTooLarge", "Request body exceeds the configured limit.")
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                var count = Interlocked.Increment(ref _queuedCount);
                if (count > _maxQueuedRequests)
                {
                    Interlocked.Decrement(ref _queuedCount);
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(503, "QueueFull", "The server request queue is full.")
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                var pending = new PendingRequest(
                    context.Request.HttpMethod,
                    context.Request.Url?.AbsolutePath ?? "/",
                    context.Request.Url?.Query ?? string.Empty,
                    body
                );
                _queue.Enqueue(pending);

                var delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                var completed = await Task.WhenAny(pending.Completion, delayTask).ConfigureAwait(false);
                if (completed == pending.Completion)
                {
                    timeoutCts.Cancel();
                    await WriteResponseAsync(context.Response, await pending.Completion.ConfigureAwait(false))
                        .ConfigureAwait(false);
                    responseCompleted = true;
                }
                else
                {
                    pending.Cancel();
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(
                                504,
                                "RequestTimeout",
                                "Timed out waiting for the host to process the request."
                            )
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                }
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (IOException) { }
            catch (OperationCanceledException) { }
            finally
            {
                if (!responseCompleted)
                {
                    try
                    {
                        context.Response.Abort();
                    }
                    catch (ObjectDisposedException) { }
                    catch (HttpListenerException) { }
                }
                else
                {
                    try
                    {
                        context.Response.Close();
                    }
                    catch (ObjectDisposedException) { }
                    catch (HttpListenerException) { }
                }

                ReleaseConnectionSemaphore();
            }
        }

        private bool IsAuthorized(string? authorizationHeader)
        {
            if (string.IsNullOrEmpty(authorizationHeader))
            {
                return false;
            }

            var actual = Encoding.UTF8.GetBytes(authorizationHeader);
            if (actual.Length != _tokenBytes.Length)
            {
                return false;
            }

            var diff = 0;
            for (var i = 0; i < actual.Length; i++)
            {
                diff |= actual[i] ^ _tokenBytes[i];
            }

            return diff == 0;
        }

        private static async Task<(bool Ok, string Body)> TryReadBodyAsync(
            HttpListenerRequest request,
            int maxBytes,
            CancellationToken cancellationToken
        )
        {
            if (!request.HasEntityBody)
            {
                return (true, string.Empty);
            }

            if (request.ContentLength64 > maxBytes)
            {
                return (false, string.Empty);
            }

            using var buffer = new MemoryStream();
            var chunk = ArrayPool<byte>.Shared.Rent(StreamReadChunkBytes);
            try
            {
                var total = 0;
                while (true)
                {
                    var read = await request
                        .InputStream.ReadAsync(chunk.AsMemory(0, StreamReadChunkBytes), cancellationToken)
                        .ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    total += read;
                    if (total > maxBytes)
                    {
                        return (false, string.Empty);
                    }

                    buffer.Write(chunk, 0, read);
                }

                return (true, Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }

        private static async Task WriteResponseAsync(HttpListenerResponse response, ServerResponse serverResponse)
        {
            var bytes = Encoding.UTF8.GetBytes(serverResponse.Body);
            response.StatusCode = serverResponse.StatusCode;
            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes.AsMemory()).ConfigureAwait(false);
            response.OutputStream.Close();
        }

        internal static Uri ValidateLoopbackBindAddress(string bindAddress)
        {
            if (string.IsNullOrWhiteSpace(bindAddress))
            {
                throw new ArgumentException("BindAddress must not be empty.", nameof(bindAddress));
            }

            if (
                !Uri.TryCreate(bindAddress, UriKind.Absolute, out var parsed)
                || !string.Equals(parsed.Scheme, "http", StringComparison.OrdinalIgnoreCase)
            )
            {
                throw new ArgumentException("BindAddress must be a valid http:// URI.", nameof(bindAddress));
            }

            if (!parsed.IsLoopback)
            {
                throw new ArgumentException("BindAddress must be a loopback address.", nameof(bindAddress));
            }

            return parsed;
        }

        private static (HttpListener Listener, Uri Endpoint) StartListener(string bindAddress)
        {
            var parsed = ValidateLoopbackBindAddress(bindAddress);
            var host = parsed.Host;
            if (parsed.Port != 0)
            {
                var prefix = "http://" + host + ":" + parsed.Port + "/";
                var listener = new HttpListener();
                listener.Prefixes.Add(prefix);
                listener.Start();
                return (listener, new Uri(prefix));
            }

            Exception? lastException = null;
            for (var attempt = 0; attempt < MaxPortRetryCount; attempt++)
            {
                var port = AllocateLoopbackPort();
                var prefix = "http://" + host + ":" + port + "/";
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add(prefix);
                    listener.Start();
                    return (listener, new Uri(prefix));
                }
                catch (HttpListenerException exception)
                {
                    lastException = exception;
                    listener.Close();
                }
            }

            throw new InvalidOperationException("Failed to bind an available loopback port.", lastException);
        }

        private static int AllocateLoopbackPort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }

        private static string GenerateToken()
        {
            var bytes = new byte[TokenByteCount];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            var chars = new char[bytes.Length * 2];
            const string hex = "0123456789abcdef";
            for (var i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = hex[bytes[i] >> 4];
                chars[(i * 2) + 1] = hex[bytes[i] & 0x0F];
            }

            return new string(chars);
        }
    }
}
