using System;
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
    public sealed class SignalHttpServerOptions
    {
        public const string DefaultBindAddress = "http://127.0.0.1:0/";
        public const int DefaultMaxQueuedRequests = 64;
        public const int DefaultMaxRequestBodyBytes = 1024 * 1024;
        public const int DefaultMaxRequestsPerStep = 16;
        public const int DefaultRequestTimeoutSeconds = 15;

        public string BindAddress { get; set; } = DefaultBindAddress;

        public string? ConnectionFilePath { get; set; }

        public int MaxQueuedRequests { get; set; } = DefaultMaxQueuedRequests;

        public int MaxRequestBodyBytes { get; set; } = DefaultMaxRequestBodyBytes;

        public int MaxRequestsPerStep { get; set; } = DefaultMaxRequestsPerStep;

        public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);

        public Func<SignalHost>? ReplayHostFactory { get; set; }

        public SignalReplayOptions? ReplayOptions { get; set; }
    }

    public sealed class SignalHttpServer : IDisposable
    {
        private const int TokenByteCount = 32;
        private const int MaxPortRetryCount = 8;
        private const int StreamReadChunkBytes = 4096;

        private sealed class ServerResponse
        {
            internal ServerResponse(int statusCode, string body)
            {
                StatusCode = statusCode;
                Body = body;
            }

            internal int StatusCode { get; }

            internal string Body { get; }

            internal static ServerResponse Json<T>(int statusCode, T payload) => new ServerResponse(statusCode, JsonSerializer.Serialize(payload, SignalHttpJson.Options));

            internal static ServerResponse Error(int statusCode, string code, string message) => Json(statusCode, new SignalErrorResponseDto { Code = code, Error = message });
        }

        private sealed class PendingRequest
        {
            private readonly TaskCompletionSource<ServerResponse> _completion = new TaskCompletionSource<ServerResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            private volatile bool _cancelled;

            internal PendingRequest(string method, string path, string body)
            {
                Method = method;
                Path = path;
                Body = body;
            }

            internal string Method { get; }

            internal string Path { get; }

            internal string Body { get; }

            internal Func<ServerResponse?>? DeferredCheck { get; set; }

            internal Task<ServerResponse> Completion => _completion.Task;

            internal bool IsCancelled => _cancelled;

            internal void Cancel() => _cancelled = true;

            internal void Complete(ServerResponse response) => _completion.TrySetResult(response);
        }

        private readonly SignalHost _host;
        private readonly SignalHttpServerOptions _options;
        private readonly ConcurrentQueue<PendingRequest> _queue = new ConcurrentQueue<PendingRequest>();
        private readonly List<PendingRequest> _deferred = new List<PendingRequest>();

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

        public SignalHttpServer(SignalHost host, SignalHttpServerOptions? options = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _options = options ?? new SignalHttpServerOptions();
            ValidateOptions(_options);
        }

        public Uri Endpoint => _endpoint ?? throw new InvalidOperationException("The HTTP server has not been started.");

        public string Token => _started ? _token : throw new InvalidOperationException("The HTTP server has not been started.");

        public string? ConnectionFilePath => _writtenConnectionFile;

        public bool IsStarted => _started && !_disposed;

        public void Start()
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
            (_listener, _endpoint) = StartListener(_options.BindAddress);
            _cancellation = new CancellationTokenSource();
            _started = true;

            if (!string.IsNullOrWhiteSpace(_options.ConnectionFilePath))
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
                SignalConnectionFile.Write(_options.ConnectionFilePath!, info);
                _writtenConnectionFile = Path.GetFullPath(_options.ConnectionFilePath!);
            }

            _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cancellation.Token));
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

            var limit = maxCount ?? _options.MaxRequestsPerStep;
            if (limit < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), "maxCount must be at least 1.");
            }

            var processed = 0;

            for (var i = _deferred.Count - 1; i >= 0; i--)
            {
                var pending = _deferred[i];
                if (pending.IsCancelled)
                {
                    _deferred.RemoveAt(i);
                    continue;
                }

                var response = pending.DeferredCheck?.Invoke();
                if (response is not null)
                {
                    pending.Complete(response);
                    _deferred.RemoveAt(i);
                    processed++;
                }
            }

            while (processed < limit && _queue.TryDequeue(out var request))
            {
                Interlocked.Decrement(ref _queuedCount);
                if (request.IsCancelled)
                {
                    continue;
                }

                var immediate = HandleRequest(request);
                if (immediate is not null)
                {
                    request.Complete(immediate);
                }
                else
                {
                    _deferred.Add(request);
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
                queued.Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
            }

            for (var i = 0; i < _deferred.Count; i++)
            {
                _deferred[i].Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
            }

            _deferred.Clear();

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
                    return HandleListNodes();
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

        private ServerResponse HandleStatus()
        {
            var nodes = _host.GetNodes();
            return ServerResponse.Json(
                200,
                new SignalStatusDto
                {
                    ProtocolVersion = SignalConnectionFile.CurrentProtocolVersion,
                    Revision = _host.Revision,
                    NodeCount = nodes.Count,
                    IsRecording = _host.IsRecording,
                    CurrentRecordingId = _host.CurrentRecordingId,
                    LastRecordingId = _host.LastRecordingId,
                }
            );
        }

        private ServerResponse HandleListNodes()
        {
            var nodes = _host.GetNodes();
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
                dto.States = new Dictionary<string, Dictionary<string, SignalValue>>(snapshot.States.Count, StringComparer.Ordinal);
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

        private ServerResponse HandleRecordingStart(PendingRequest request)
        {
            string? recordingId = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<SignalRecordingStartRequestDto>(request.Body, SignalHttpJson.Options);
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
                return ServerResponse.Json(200, new SignalRecordingResponseDto { RecordingId = id, IsRecording = true });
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

        private ServerResponse HandleReplay(PendingRequest request)
        {
            var store = _host.RecordingStore;
            if (store is null || _options.ReplayHostFactory is null)
            {
                return ServerResponse.Error(501, "ReplayNotConfigured", "This server does not have a recording store and replay host factory configured.");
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
                return ServerResponse.Error(400, "MissingRecording", "No recording id was specified and no recording has completed on this host.");
            }

            var result = SignalReplayer.ReplayAsync(store, targetId!, _options.ReplayHostFactory, _options.ReplayOptions).GetAwaiter().GetResult();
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
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (HttpListenerException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                _ = Task.Run(() => HandleHttpContextAsync(context, cancellationToken), cancellationToken);
            }
        }

        private async Task HandleHttpContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            try
            {
                if (!string.IsNullOrEmpty(context.Request.Headers["Origin"]))
                {
                    await WriteResponseAsync(context.Response, ServerResponse.Error(403, "OriginRejected", "Cross-origin requests are not allowed.")).ConfigureAwait(false);
                    return;
                }

                if (!IsAuthorized(context.Request.Headers["Authorization"]))
                {
                    await WriteResponseAsync(context.Response, ServerResponse.Error(401, "Unauthorized", "Missing or invalid Bearer token.")).ConfigureAwait(false);
                    return;
                }

                var (bodyOk, body) = await TryReadBodyAsync(context.Request, _options.MaxRequestBodyBytes, cancellationToken).ConfigureAwait(false);
                if (!bodyOk)
                {
                    await WriteResponseAsync(context.Response, ServerResponse.Error(413, "PayloadTooLarge", "Request body exceeds the configured limit.")).ConfigureAwait(false);
                    return;
                }

                var count = Interlocked.Increment(ref _queuedCount);
                if (count > _options.MaxQueuedRequests)
                {
                    Interlocked.Decrement(ref _queuedCount);
                    await WriteResponseAsync(context.Response, ServerResponse.Error(503, "QueueFull", "The server request queue is full.")).ConfigureAwait(false);
                    return;
                }

                var pending = new PendingRequest(context.Request.HttpMethod, context.Request.Url?.AbsolutePath ?? "/", body);
                _queue.Enqueue(pending);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(_options.RequestTimeout);
                var delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                var completed = await Task.WhenAny(pending.Completion, delayTask).ConfigureAwait(false);
                if (completed == pending.Completion)
                {
                    await WriteResponseAsync(context.Response, await pending.Completion.ConfigureAwait(false)).ConfigureAwait(false);
                }
                else
                {
                    pending.Cancel();
                    await WriteResponseAsync(context.Response, ServerResponse.Error(504, "RequestTimeout", "Timed out waiting for the host to process the request.")).ConfigureAwait(false);
                }
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (IOException) { }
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

        private static async Task<(bool Ok, string Body)> TryReadBodyAsync(HttpListenerRequest request, int maxBytes, CancellationToken cancellationToken)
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
            var chunk = new byte[StreamReadChunkBytes];
            var total = 0;
            while (true)
            {
                var read = await request.InputStream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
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

        private static (HttpListener Listener, Uri Endpoint) StartListener(string bindAddress)
        {
            if (!Uri.TryCreate(bindAddress, UriKind.Absolute, out var parsed) || !string.Equals(parsed.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("BindAddress must be a valid http:// URI.", nameof(bindAddress));
            }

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

        private static void ValidateOptions(SignalHttpServerOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.BindAddress))
            {
                throw new ArgumentException("BindAddress must not be empty.", nameof(options));
            }

            if (options.MaxRequestBodyBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRequestBodyBytes must be positive.");
            }

            if (options.RequestTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "RequestTimeout must be positive.");
            }

            if (options.MaxRequestsPerStep < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRequestsPerStep must be positive.");
            }

            if (options.MaxQueuedRequests < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxQueuedRequests must be positive.");
            }
        }
    }
}
