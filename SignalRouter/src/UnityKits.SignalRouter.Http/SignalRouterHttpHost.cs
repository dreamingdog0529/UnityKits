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
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Http
{
    public sealed class SignalRouterHttpHost : IDisposable
    {
        private const int TokenByteCount = 32;
        private const int MaxPortRetryCount = 8;
        private const int StreamReadChunkBytes = 4096;

        private sealed class HostResponse
        {
            internal HostResponse(int statusCode, string body)
            {
                StatusCode = statusCode;
                Body = body;
            }

            internal int StatusCode { get; }

            internal string Body { get; }

            internal static HostResponse Json<T>(int statusCode, T payload) => new HostResponse(statusCode, JsonSerializer.Serialize(payload, SignalRouterWireJson.Options));

            internal static HostResponse Error(int statusCode, string code, string message) => Json(statusCode, new ErrorResponseDto { Code = code, Error = message });
        }

        private sealed class PendingRequest
        {
            private readonly TaskCompletionSource<HostResponse> _completion = new TaskCompletionSource<HostResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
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

            internal Func<HostResponse?>? DeferredCheck { get; set; }

            internal Task<HostResponse> Completion => _completion.Task;

            internal bool IsCancelled => _cancelled;

            internal void Cancel() => _cancelled = true;

            internal void Complete(HostResponse response) => _completion.TrySetResult(response);
        }

        private sealed class RecordingObserverBridge : IRecordingObserver
        {
            internal bool Completed { get; private set; }

            internal bool Opened { get; private set; }

            internal bool Closed { get; private set; }

            internal OperationId RecordingId { get; private set; }

            internal string? Reason { get; private set; }

            internal string? ErrorCode { get; private set; }

            public void OnOpened(OperationId recording)
            {
                RecordingId = recording;
                Opened = true;
                Completed = true;
            }

            public void OnOpenRefused(OperationId recording, string reasonCode)
            {
                RecordingId = recording;
                ErrorCode = reasonCode;
                Completed = true;
            }

            public void OnClosed(OperationId recording, RecordingCloseReason reason)
            {
                RecordingId = recording;
                Closed = true;
                Reason = reason.IsCompleted ? "Completed" : reason.Reason.Value;
                Completed = true;
            }

            public void OnFailed(OperationId recording, string reasonCode)
            {
                RecordingId = recording;
                ErrorCode = reasonCode;
                Completed = true;
            }
        }

        private readonly SignalRouterKernel _kernel;
        private readonly HttpHostOptions _options;
        private readonly ConcurrentQueue<PendingRequest> _queue = new ConcurrentQueue<PendingRequest>();
        private readonly List<PendingRequest> _deferred = new List<PendingRequest>();
        private HttpListener? _listener;
        private CancellationTokenSource? _cancellation;
        private Task? _acceptLoop;
        private Uri? _endpoint;
        private string _token = string.Empty;
        private byte[] _tokenBytes = Array.Empty<byte>();
        private string? _writtenConnectionFile;
        private string? _lastRecordingId;
        private int _queuedCount;
        private bool _started;
        private bool _disposed;

        public SignalRouterHttpHost(SignalRouterKernel kernel, HttpHostOptions? options = null)
        {
            _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
            _options = options ?? new HttpHostOptions();
            ValidateOptions(_options);
        }

        public Uri Endpoint => _endpoint ?? throw new InvalidOperationException("The HTTP host has not been started.");

        public string Token => _started ? _token : throw new InvalidOperationException("The HTTP host has not been started.");

        public string? ConnectionFilePath => _writtenConnectionFile;

        public void Start()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalRouterHttpHost));
            }

            if (_started)
            {
                throw new InvalidOperationException("The HTTP host has already been started.");
            }

            _token = GenerateToken();
            _tokenBytes = Encoding.UTF8.GetBytes("Bearer " + _token);
            (_listener, _endpoint) = StartListener(_options.BindAddress);
            _cancellation = new CancellationTokenSource();
            _started = true;

            if (!string.IsNullOrWhiteSpace(_options.ConnectionFilePath))
            {
                var data = new ConnectionFileData
                {
                    ProtocolVersion = ConnectionFile.CurrentProtocolVersion,
                    ProcessId = Process.GetCurrentProcess().Id,
                    Url = _endpoint.ToString(),
                    Port = _endpoint.Port,
                    Token = _token,
                    StartedAtUtc = DateTimeOffset.UtcNow,
                };
                ConnectionFile.Write(_options.ConnectionFilePath!, data);
                _writtenConnectionFile = Path.GetFullPath(_options.ConnectionFilePath!);
            }

            _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cancellation.Token));
        }

        public int ProcessPendingRequests(int? maxCount = null)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalRouterHttpHost));
            }

            if (!_started)
            {
                return 0;
            }

            var limit = maxCount ?? _options.MaxRequestsPerAdvance;
            if (limit < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), "The request processing limit must be at least 1.");
            }

            var processed = 0;

            for (var index = _deferred.Count - 1; index >= 0; index--)
            {
                var pending = _deferred[index];
                if (pending.IsCancelled)
                {
                    _deferred.RemoveAt(index);
                    continue;
                }

                var response = pending.DeferredCheck?.Invoke();
                if (response != null)
                {
                    pending.Complete(response);
                    _deferred.RemoveAt(index);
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
                if (immediate != null)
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

            if (_listener != null)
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
                queued.Complete(HostResponse.Error(503, "HostShuttingDown", "The HTTP host is shutting down."));
            }

            for (var i = 0; i < _deferred.Count; i++)
            {
                _deferred[i].Complete(HostResponse.Error(503, "HostShuttingDown", "The HTTP host is shutting down."));
            }

            _deferred.Clear();

            if (_writtenConnectionFile != null)
            {
                ConnectionFile.Delete(_writtenConnectionFile);
                _writtenConnectionFile = null;
            }

            if (_acceptLoop != null)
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

        private HostResponse? HandleRequest(PendingRequest request)
        {
            var method = request.Method;
            var path = request.Path;

            if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(path, SignalRouterHttpRoutes.Nodes, StringComparison.Ordinal))
                {
                    return HandleListNodes();
                }

                if (path.StartsWith(SignalRouterHttpRoutes.Nodes + "/", StringComparison.Ordinal))
                {
                    var nodeId = Uri.UnescapeDataString(path.Substring(SignalRouterHttpRoutes.Nodes.Length + 1));
                    return HandleGetNode(nodeId);
                }

                if (path.StartsWith(SignalRouterHttpRoutes.Operations + "/", StringComparison.Ordinal))
                {
                    var operationId = Uri.UnescapeDataString(path.Substring(SignalRouterHttpRoutes.Operations.Length + 1));
                    return HandleGetOperation(operationId);
                }
            }
            else if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(path, SignalRouterHttpRoutes.Invocations, StringComparison.Ordinal))
                {
                    return HandleInvoke(request);
                }

                if (string.Equals(path, SignalRouterHttpRoutes.RecordingStart, StringComparison.Ordinal))
                {
                    return HandleRecordingStart(request);
                }

                if (string.Equals(path, SignalRouterHttpRoutes.RecordingStop, StringComparison.Ordinal))
                {
                    return HandleRecordingStop(request);
                }

                if (string.Equals(path, SignalRouterHttpRoutes.Replay, StringComparison.Ordinal))
                {
                    return HandleReplay(request);
                }
            }

            return HostResponse.Error(404, "NotFound", "Unknown endpoint: " + method + " " + path);
        }

        private HostResponse HandleListNodes()
        {
            var nodes = _kernel.Registry.GetNodes();
            var dto = new NodesResponseDto();
            for (var i = 0; i < nodes.Count; i++)
            {
                dto.Nodes.Add(ToNodeDto(nodes[i]));
            }

            return HostResponse.Json(200, dto);
        }

        private HostResponse HandleGetNode(string rawNodeId)
        {
            if (!NodeId.TryParse(rawNodeId, out var nodeId))
            {
                return HostResponse.Error(400, "InvalidNodeId", "Invalid node id.");
            }

            if (!_kernel.Registry.TryGetNode(nodeId, out var node) || node == null)
            {
                return HostResponse.Error(404, "NodeNotFound", "Node not found: " + rawNodeId);
            }

            return HostResponse.Json(200, ToNodeDto(node));
        }

        private HostResponse HandleGetOperation(string rawOperationId)
        {
            if (!OperationId.TryParse(rawOperationId, out var operationId))
            {
                return HostResponse.Error(400, "InvalidOperationId", "Invalid operation id.");
            }

            var answer = _kernel.GetOperation(operationId);
            return ToOperationResponse(operationId, answer);
        }

        private HostResponse? HandleInvoke(PendingRequest request)
        {
            InvocationRequestDto? payload;
            try
            {
                payload = JsonSerializer.Deserialize<InvocationRequestDto>(request.Body, SignalRouterWireJson.Options);
            }
            catch (JsonException exception)
            {
                return HostResponse.Error(400, "InvalidJson", exception.Message);
            }

            if (payload == null || !NodeId.TryParse(payload.NodeId, out var nodeId) || !CapabilityId.TryParse(payload.CapabilityId, out var capabilityId))
            {
                return HostResponse.Error(400, "InvalidInvocation", "Both valid nodeId and capabilityId are required.");
            }

            Dictionary<string, FieldValue>? arguments = null;
            if (payload.Arguments != null && payload.Arguments.Count > 0)
            {
                arguments = new Dictionary<string, FieldValue>(StringComparer.Ordinal);
                try
                {
                    foreach (var pair in payload.Arguments)
                    {
                        arguments[pair.Key] = SignalRouterWireJson.FromJsonElement(pair.Value);
                    }
                }
                catch (Exception exception) when (exception is FormatException || exception is ArgumentException)
                {
                    return HostResponse.Error(400, "InvalidArguments", exception.Message);
                }
            }

            InvocationContext context;
            try
            {
                context = new InvocationContext(origin: "http", correlationId: payload.CorrelationId);
            }
            catch (ArgumentException exception)
            {
                return HostResponse.Error(400, "InvalidContext", exception.Message);
            }

            OperationId operationId;
            try
            {
                operationId = _kernel.Submit(nodeId, capabilityId, arguments, context);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                return HostResponse.Error(400, "SubmissionFailed", exception.Message);
            }

            if (!payload.WaitForCompletion)
            {
                return HostResponse.Json(202, new OperationResponseDto { OperationId = operationId.Value, Status = "Pending" });
            }

            request.DeferredCheck = () =>
            {
                var answer = _kernel.GetOperation(operationId);
                if (answer.Kind == QueryAnswerKind.Pending)
                {
                    return null;
                }

                return ToOperationResponse(operationId, answer);
            };
            return null;
        }

        private HostResponse? HandleRecordingStart(PendingRequest request)
        {
            string? scope = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<RecordingStartRequestDto>(request.Body, SignalRouterWireJson.Options);
                    scope = dto?.Scope;
                }
                catch (JsonException exception)
                {
                    return HostResponse.Error(400, "InvalidJson", exception.Message);
                }
            }

            var observer = new RecordingObserverBridge();
            OperationId recordingId;
            try
            {
                recordingId = _kernel.Recording.Start(scope, observer);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                return HostResponse.Error(400, "RecordingStartFailed", exception.Message);
            }

            _lastRecordingId = recordingId.Value;
            request.DeferredCheck = () =>
            {
                if (!observer.Completed)
                {
                    return null;
                }

                if (observer.Opened)
                {
                    return HostResponse.Json(200, new RecordingResponseDto { RecordingId = observer.RecordingId.Value, IsRecording = true });
                }

                return HostResponse.Error(409, observer.ErrorCode ?? "RecordingStartFailed", "Recording could not start.");
            };
            return null;
        }

        private HostResponse? HandleRecordingStop(PendingRequest request)
        {
            if (!_kernel.Recording.IsRecording)
            {
                return HostResponse.Error(409, "NotRecording", "No recording is currently active.");
            }

            var observer = new RecordingObserverBridge();
            try
            {
                _kernel.Recording.Stop(observer);
            }
            catch (InvalidOperationException exception)
            {
                return HostResponse.Error(409, "RecordingStopFailed", exception.Message);
            }

            request.DeferredCheck = () =>
            {
                if (!observer.Completed)
                {
                    return null;
                }

                if (observer.Closed)
                {
                    _lastRecordingId = observer.RecordingId.Value;
                    return HostResponse.Json(
                        200,
                        new RecordingResponseDto
                        {
                            RecordingId = observer.RecordingId.Value,
                            IsRecording = false,
                            Reason = observer.Reason,
                        }
                    );
                }

                return HostResponse.Error(500, observer.ErrorCode ?? "RecordingStopFailed", "Recording failed to close cleanly.");
            };
            return null;
        }

        private HostResponse HandleReplay(PendingRequest request)
        {
            if (_options.SessionStore == null || _options.ReplayEnvironmentFactory == null)
            {
                return HostResponse.Error(501, "ReplayNotConfigured", "This host does not have a session store and replay environment factory configured.");
            }

            string? recording = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<ReplayRequestDto>(request.Body, SignalRouterWireJson.Options);
                    recording = dto?.Recording;
                }
                catch (JsonException exception)
                {
                    return HostResponse.Error(400, "InvalidJson", exception.Message);
                }
            }

            var sessionId = string.IsNullOrWhiteSpace(recording) ? _lastRecordingId : recording;
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return HostResponse.Error(400, "MissingRecording", "No recording id was specified and no recording has completed on this host.");
            }

            try
            {
                var replayer = new SessionReplayer();
                var report = replayer.ReplayAsync(_options.SessionStore, sessionId!, _options.ReplayEnvironmentFactory).GetAwaiter().GetResult();
                var response = new ReplayResponseDto
                {
                    Recording = sessionId!,
                    Status = report.Status.ToString(),
                    RefusalCode = report.Refusal?.Code,
                    DetailCode = report.DetailCode ?? report.Comparison?.IncomparableReason?.Value,
                };
                if (report.Diff != null)
                {
                    response.Diff = new List<SemanticDiffEntryDto>(report.Diff.Entries.Length);
                    for (var i = 0; i < report.Diff.Entries.Length; i++)
                    {
                        var entry = report.Diff.Entries[i];
                        response.Diff.Add(
                            new SemanticDiffEntryDto
                            {
                                Path = entry.Path,
                                Kind = entry.DetailCode,
                                Expected = entry.Recorded,
                                Actual = entry.Actual,
                            }
                        );
                    }
                }

                return HostResponse.Json(report.Status == ReplayStatus.Matched ? 200 : 409, response);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is KeyNotFoundException || exception is FileNotFoundException || exception is InvalidOperationException)
            {
                return HostResponse.Error(400, "ReplayFailed", exception.Message);
            }
        }

        private static NodeSummaryDto ToNodeDto(ObservedNode node)
        {
            var dto = new NodeSummaryDto
            {
                Id = node.Key,
                Role = node.Role.Value,
                Parent = node.Parent,
                VisibleChildCount = node.VisibleChildCount,
            };
            for (var i = 0; i < node.Attributes.Length; i++)
            {
                var attribute = node.Attributes[i];
                dto.Attributes[attribute.Name] = attribute.Redacted ? "(redacted)" : SignalRouterWireJson.ToJsonObject(attribute.Value);
            }

            for (var i = 0; i < node.Capabilities.Length; i++)
            {
                var cap = node.Capabilities[i];
                dto.Capabilities.Add(new CapabilityStateDto { Id = cap.Capability.Value, Available = cap.Available });
            }

            return dto;
        }

        private static HostResponse ToOperationResponse(OperationId operationId, QueryAnswer answer)
        {
            var dto = new OperationResponseDto { OperationId = operationId.Value, Status = answer.Kind.ToString() };
            switch (answer.Kind)
            {
                case QueryAnswerKind.Pending:
                    return HostResponse.Json(200, dto);
                case QueryAnswerKind.Terminal:
                    dto.Outcome = answer.TerminalOutcome.ToString();
                    if (answer.TerminalOutcome == InteractionOutcome.Rejected)
                    {
                        try
                        {
                            dto.Reason = answer.RejectionReason.Value;
                        }
                        catch (InvalidOperationException) { }
                    }

                    return HostResponse.Json(200, dto);
                case QueryAnswerKind.OutcomeUnknown:
                    dto.Outcome = InteractionOutcome.OutcomeUnknown.ToString();
                    return HostResponse.Json(200, dto);
                default:
                    return HostResponse.Error(404, "OperationNotFound", "Operation not found: " + operationId.Value);
            }
        }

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
                    await WriteResponseAsync(context.Response, HostResponse.Error(403, "OriginRejected", "Cross-origin requests are not allowed.")).ConfigureAwait(false);
                    return;
                }

                if (!IsAuthorized(context.Request.Headers["Authorization"]))
                {
                    await WriteResponseAsync(context.Response, HostResponse.Error(401, "Unauthorized", "Missing or invalid Bearer token.")).ConfigureAwait(false);
                    return;
                }

                var (bodyOk, body) = await TryReadBodyAsync(context.Request, _options.MaxRequestBodyBytes, cancellationToken).ConfigureAwait(false);
                if (!bodyOk)
                {
                    await WriteResponseAsync(context.Response, HostResponse.Error(413, "PayloadTooLarge", "Request body exceeds the configured limit.")).ConfigureAwait(false);
                    return;
                }

                var count = Interlocked.Increment(ref _queuedCount);
                if (count > _options.MaxQueuedRequests)
                {
                    Interlocked.Decrement(ref _queuedCount);
                    await WriteResponseAsync(context.Response, HostResponse.Error(503, "QueueFull", "The host request queue is full.")).ConfigureAwait(false);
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
                    await WriteResponseAsync(context.Response, HostResponse.Error(504, "RequestTimeout", "Timed out waiting for the host to process the request.")).ConfigureAwait(false);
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

        private static async Task WriteResponseAsync(HttpListenerResponse response, HostResponse hostResponse)
        {
            var bytes = Encoding.UTF8.GetBytes(hostResponse.Body);
            response.StatusCode = hostResponse.StatusCode;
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

        private static void ValidateOptions(HttpHostOptions options)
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

            if (options.MaxRequestsPerAdvance < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRequestsPerAdvance must be positive.");
            }

            if (options.MaxQueuedRequests < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxQueuedRequests must be positive.");
            }
        }
    }
}
