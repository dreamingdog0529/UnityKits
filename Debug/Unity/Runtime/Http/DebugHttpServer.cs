using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Http
{
    public sealed class DebugHttpServer : IDisposable, IAsyncDisposable
    {
        private const int MaxPortRetryCount = 8;
        private const int ReadBufferSize = 4096;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };
        private static readonly Encoding _utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly DebugHub _hub;
        private readonly DebugHttpOptions _options;
        private readonly ConcurrentQueue<PendingRequest> _queue = new();
        private readonly ConcurrentDictionary<int, Task> _inFlight = new();
        private readonly object _dispatchGate = new();
        private readonly object _lifecycleGate = new();

        private HttpListener? _listener;
        private CancellationTokenSource? _cancellation;
        private Task? _acceptLoop;
        private int _nextHandlerId;
        private volatile bool _disposed;

        public DebugHttpServer(DebugHub hub, DebugHttpOptions? options = null)
        {
            _hub = hub ?? throw new ArgumentNullException(nameof(hub));
            _options = options ?? new DebugHttpOptions();
            _options.Validate();
        }

        public bool IsRunning => _listener is { IsListening: true };

        public Uri? BaseUri { get; private set; }

        public int BoundPort { get; private set; }

        public static DebugHttpServer Start(DebugHub hub, DebugHttpOptions? options = null)
        {
            var server = new DebugHttpServer(hub, options);
            try
            {
                server.Start();
                return server;
            }
            catch
            {
                server.Dispose();
                throw;
            }
        }

        public static DebugHttpServer Start(DebugHub hub, Action<DebugHttpOptions> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            var options = new DebugHttpOptions();
            configure(options);
            return Start(hub, options);
        }

        public void Start()
        {
            lock (_lifecycleGate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(DebugHttpServer));
                if (_listener is not null)
                    throw new InvalidOperationException("DebugHttpServer has already been started.");

                var (listener, port) = BindListener();
                _listener = listener;
                BoundPort = port;
                BaseUri = new Uri($"http://{_options.Host}:{port}/");
                _cancellation = new CancellationTokenSource();
                _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cancellation.Token));
            }
        }

        public int Pump(int maxRequests = 64)
        {
            if (maxRequests <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequests),
                    maxRequests,
                    "maxRequests must be positive."
                );

            var processed = 0;
            while (processed < maxRequests && _queue.TryDequeue(out var pending))
            {
                if (pending.IsCancelled)
                    continue;

                var response = DispatchSafe(pending.Method, pending.Path, pending.QuerySection, pending.Body);
                pending.Complete(response);
                processed++;
            }

            return processed;
        }

        public void Dispose()
        {
            var (listener, acceptLoop, cancellation) = BeginShutdown();
            try
            {
                // Linux の HttpListener.Stop は未送信応答を既定の 200 OK で閉じるため、
                // 処理中ハンドラが 503 を書き終えるのを待ってからリスナーを停止する
                var inFlight = GetInFlightTasks();
                if (inFlight.Length > 0)
                {
                    try
                    {
                        Task.WhenAll(inFlight).Wait(TimeSpan.FromSeconds(1));
                    }
                    catch (AggregateException) { }
                }

                StopAndCloseListenerSafe(listener);

                if (acceptLoop is not null)
                {
                    try
                    {
                        acceptLoop.Wait(TimeSpan.FromSeconds(2));
                    }
                    catch (AggregateException) { }
                }
            }
            finally
            {
                StopAndCloseListenerSafe(listener);
                cancellation?.Dispose();
            }
        }

        public ValueTask DisposeAsync() => StopAsync();

        public async ValueTask StopAsync(CancellationToken cancellationToken = default)
        {
            var (listener, acceptLoop, cancellation) = BeginShutdown();
            try
            {
                var inFlight = GetInFlightTasks();
                if (inFlight.Length > 0)
                {
                    using var inFlightCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    inFlightCts.CancelAfter(TimeSpan.FromSeconds(1));
                    var inFlightAll = Task.WhenAll(inFlight);
                    var completed = await Task.WhenAny(inFlightAll, Task.Delay(Timeout.Infinite, inFlightCts.Token))
                        .ConfigureAwait(false);
                    if (completed == inFlightAll)
                    {
                        try
                        {
                            await inFlightAll.ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { }
                    }
                }

                StopAndCloseListenerSafe(listener);

                if (acceptLoop is not null)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
                    var timeoutTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                    var completed = await Task.WhenAny(acceptLoop, timeoutTask).ConfigureAwait(false);
                    if (completed == acceptLoop)
                    {
                        try
                        {
                            await acceptLoop.ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { }
                    }
                }
            }
            finally
            {
                StopAndCloseListenerSafe(listener);
                cancellation?.Dispose();
            }
        }

        private (HttpListener? Listener, Task? AcceptLoop, CancellationTokenSource? Cancellation) BeginShutdown()
        {
            HttpListener? listener;
            CancellationTokenSource? cancellation;
            Task? acceptLoop;

            lock (_lifecycleGate)
            {
                if (_disposed)
                    return (null, null, null);

                _disposed = true;
                listener = _listener;
                cancellation = _cancellation;
                acceptLoop = _acceptLoop;
                _listener = null;
                _cancellation = null;
                _acceptLoop = null;
            }

            while (_queue.TryDequeue(out var pending))
            {
                pending.Complete(
                    HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                );
            }

            try
            {
                cancellation?.Cancel();
            }
            catch (ObjectDisposedException) { }

            return (listener, acceptLoop, cancellation);
        }

        private Task[] GetInFlightTasks()
        {
            if (_inFlight.IsEmpty)
                return Array.Empty<Task>();

            var list = new List<Task>();
            foreach (var pair in _inFlight)
            {
                list.Add(pair.Value);
            }

            return list.ToArray();
        }

        private static void StopAndCloseListenerSafe(HttpListener? listener)
        {
            if (listener is null)
                return;

            try
            {
                if (listener.IsListening)
                    listener.Stop();
            }
            catch (ObjectDisposedException) { }
            catch (HttpListenerException) { }

            try
            {
                listener.Close();
            }
            catch (ObjectDisposedException) { }
            catch (HttpListenerException) { }
        }

        private (HttpListener Listener, int Port) BindListener()
        {
            if (_options.Port > 0)
            {
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://{_options.Host}:{_options.Port}/");
                listener.Start();
                return (listener, _options.Port);
            }

            Exception? lastError = null;
            for (var attempt = 0; attempt < MaxPortRetryCount; attempt++)
            {
                var port = AllocateEphemeralPort();
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://{_options.Host}:{port}/");
                try
                {
                    listener.Start();
                    return (listener, port);
                }
                catch (HttpListenerException ex)
                {
                    lastError = ex;
                    listener.Close();
                }
            }

            throw new InvalidOperationException("Failed to bind DebugHttpServer to an ephemeral port.", lastError);
        }

        private static int AllocateEphemeralPort()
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

                var handlerId = Interlocked.Increment(ref _nextHandlerId);
                var handlerTask = Task.Run(
                    () => HandleContextTrackedAsync(handlerId, context, cancellationToken),
                    CancellationToken.None
                );
                _inFlight[handlerId] = handlerTask;
                if (handlerTask.IsCompleted)
                    _inFlight.TryRemove(handlerId, out _);
            }
        }

        private async Task HandleContextTrackedAsync(
            int handlerId,
            HttpListenerContext context,
            CancellationToken serverCancellation
        )
        {
            try
            {
                await HandleContextAsync(context, serverCancellation).ConfigureAwait(false);
            }
            finally
            {
                _inFlight.TryRemove(handlerId, out _);
            }
        }

        private async Task HandleContextAsync(HttpListenerContext context, CancellationToken serverCancellation)
        {
            HttpResponseData response;
            try
            {
                response = await ProcessRequestAsync(context.Request, serverCancellation).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                response = HttpResponseData.Error(500, "internalError", ex.Message);
            }

            try
            {
                var payloadBytes = _utf8NoBom.GetBytes(response.Body);
                context.Response.StatusCode = response.StatusCode;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentEncoding = _utf8NoBom;
                context.Response.ContentLength64 = payloadBytes.Length;
                // シャットダウン時の 503 応答自体が serverCancellation で中断されないよう CancellationToken.None で書き込む
                await context
                    .Response.OutputStream.WriteAsync(payloadBytes.AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
                context.Response.Close();
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }

        private async Task<HttpResponseData> ProcessRequestAsync(
            HttpListenerRequest request,
            CancellationToken serverCancellation
        )
        {
            if (_disposed || serverCancellation.IsCancellationRequested)
            {
                return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
            }

            if (!IsAuthorized(request))
            {
                return HttpResponseData.Error(401, "unauthorized", "Missing or invalid bearer token.");
            }

            var method = request.HttpMethod ?? "GET";
            var path = request.Url?.AbsolutePath ?? "/";
            var querySection = request.QueryString["section"];

            string? body = null;
            if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                var (ok, text, errorResponse) = await TryReadBodyAsync(request, serverCancellation)
                    .ConfigureAwait(false);
                if (!ok)
                    return errorResponse!;

                body = text;
            }

            if (_options.AutoDispatch)
            {
                lock (_dispatchGate)
                {
                    return DispatchSafe(method, path, querySection, body);
                }
            }

            var pending = new PendingRequest(method, path, querySection, body);
            _queue.Enqueue(pending);
            if (_disposed || serverCancellation.IsCancellationRequested)
            {
                pending.Cancel();
                return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
            }

            CancellationTokenSource timeoutCts;
            try
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverCancellation);
            }
            catch (ObjectDisposedException)
            {
                pending.Cancel();
                return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
            }

            using (timeoutCts)
            {
                timeoutCts.CancelAfter(_options.RequestTimeout);
                var timeoutTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);

                var completed = await Task.WhenAny(pending.Completion, timeoutTask).ConfigureAwait(false);
                if (completed == pending.Completion)
                {
                    return await pending.Completion.ConfigureAwait(false);
                }
            }

            pending.Cancel();
            return _disposed || serverCancellation.IsCancellationRequested
                ? HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                : HttpResponseData.Error(
                    504,
                    "timeout",
                    "Timed out waiting for the host main thread to pump debug requests."
                );
        }

        private bool IsAuthorized(HttpListenerRequest request)
        {
            var expectedToken = _options.BearerToken;
            if (string.IsNullOrEmpty(expectedToken))
                return true;

            var header = request.Headers["Authorization"];
            if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return false;

            var actualToken = header.Substring("Bearer ".Length);
            return FixedTimeEquals(actualToken, expectedToken!);
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            var diff = a.Length ^ b.Length;
            var maxLen = Math.Max(a.Length, b.Length);
            for (var i = 0; i < maxLen; i++)
            {
                var ca = i < a.Length ? a[i] : '\0';
                var cb = i < b.Length ? b[i] : '\0';
                diff |= ca ^ cb;
            }

            return diff == 0;
        }

        private async Task<(bool Ok, string? Body, HttpResponseData? Error)> TryReadBodyAsync(
            HttpListenerRequest request,
            CancellationToken serverCancellation
        )
        {
            if (request.ContentLength64 > _options.MaxRequestBodyBytes)
            {
                return (
                    false,
                    null,
                    HttpResponseData.Error(
                        413,
                        "payloadTooLarge",
                        $"Request body exceeds limit of {_options.MaxRequestBodyBytes} bytes."
                    )
                );
            }

            CancellationTokenSource readCts;
            try
            {
                readCts = CancellationTokenSource.CreateLinkedTokenSource(serverCancellation);
            }
            catch (ObjectDisposedException)
            {
                return (
                    false,
                    null,
                    HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                );
            }

            var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferSize);
            try
            {
                using (readCts)
                {
                    readCts.CancelAfter(_options.RequestTimeout);
                    using var memory = new MemoryStream();
                    var total = 0;
                    while (true)
                    {
                        var read = await request
                            .InputStream.ReadAsync(buffer.AsMemory(0, ReadBufferSize), readCts.Token)
                            .ConfigureAwait(false);
                        if (read == 0)
                            break;

                        total += read;
                        if (total > _options.MaxRequestBodyBytes)
                        {
                            return (
                                false,
                                null,
                                HttpResponseData.Error(
                                    413,
                                    "payloadTooLarge",
                                    $"Request body exceeds limit of {_options.MaxRequestBodyBytes} bytes."
                                )
                            );
                        }

                        memory.Write(buffer, 0, read);
                    }

                    // JSON は RFC 8259 で UTF-8 が既定のため、charset 明示が無い場合は UTF-8 を用いる
                    var encoding =
                        HasExplicitCharset(request.ContentType) && request.ContentEncoding is not null
                            ? request.ContentEncoding
                            : _utf8NoBom;
                    var text = memory.TryGetBuffer(out var segment)
                        ? encoding.GetString(segment.Array!, segment.Offset, segment.Count)
                        : encoding.GetString(memory.ToArray());
                    return (true, text, null);
                }
            }
            catch (OperationCanceledException)
            {
                return (
                    false,
                    null,
                    _disposed || serverCancellation.IsCancellationRequested
                        ? HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                        : HttpResponseData.Error(408, "requestTimeout", "Timed out reading request body.")
                );
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static bool HasExplicitCharset(string? contentType) =>
            contentType is not null && contentType.Contains("charset=", StringComparison.OrdinalIgnoreCase);

        private HttpResponseData DispatchSafe(string method, string path, string? querySection, string? body)
        {
            try
            {
                return Dispatch(method, path, querySection, body);
            }
            catch (Exception ex)
            {
                return HttpResponseData.Error(500, "internalError", ex.Message);
            }
        }

        private HttpResponseData Dispatch(string method, string path, string? querySection, string? body)
        {
            var trimmed = path.TrimEnd('/');
            if (trimmed.Length == 0)
                trimmed = "/";

            if (string.Equals(trimmed, "/health", StringComparison.Ordinal))
            {
                if (!IsMethod(method, "GET"))
                    return MethodNotAllowed("GET");

                return HttpResponseData.Json(
                    200,
                    new
                    {
                        status = "ok",
                        sectionCount = _hub.Sections.Count,
                        controlCount = _hub.Controls.Count,
                    },
                    _jsonOptions
                );
            }

            if (string.Equals(trimmed, "/snapshot", StringComparison.Ordinal))
            {
                if (!IsMethod(method, "GET"))
                    return MethodNotAllowed("GET");

                if (!string.IsNullOrEmpty(querySection))
                {
                    var single = _hub.CaptureSection(querySection!);
                    return single is null
                        ? HttpResponseData.Error(404, "notFound", $"Section '{querySection}' is not registered.")
                        : HttpResponseData.Json(200, single, _jsonOptions);
                }

                return HttpResponseData.Json(200, _hub.CaptureSnapshot(), _jsonOptions);
            }

            if (string.Equals(trimmed, "/sections", StringComparison.Ordinal))
            {
                if (!IsMethod(method, "GET"))
                    return MethodNotAllowed("GET");

                var sections = _hub.Sections.Sections;
                var names = new string[sections.Count];
                for (var i = 0; i < sections.Count; i++)
                {
                    names[i] = sections[i].Name;
                }

                return HttpResponseData.Json(200, new { sections = names }, _jsonOptions);
            }

            const string sectionsPrefix = "/sections/";
            if (trimmed.StartsWith(sectionsPrefix, StringComparison.Ordinal))
            {
                if (!IsMethod(method, "GET"))
                    return MethodNotAllowed("GET");

                var rawName = trimmed.Substring(sectionsPrefix.Length);
                var name = Uri.UnescapeDataString(rawName);
                var captured = _hub.CaptureSection(name);
                return captured is null
                    ? HttpResponseData.Error(404, "notFound", $"Section '{name}' is not registered.")
                    : HttpResponseData.Json(200, captured, _jsonOptions);
            }

            if (string.Equals(trimmed, "/controls", StringComparison.Ordinal))
            {
                if (!IsMethod(method, "GET"))
                    return MethodNotAllowed("GET");

                return HttpResponseData.Json(200, new { controls = _hub.Controls.CaptureSnapshots() }, _jsonOptions);
            }

            const string controlsPrefix = "/controls/";
            if (trimmed.StartsWith(controlsPrefix, StringComparison.Ordinal))
            {
                var remainder = trimmed.Substring(controlsPrefix.Length);
                const string invokeSuffix = "/invoke";
                const string valueSuffix = "/value";

                if (remainder.EndsWith(invokeSuffix, StringComparison.Ordinal))
                {
                    if (!IsMethod(method, "POST"))
                        return MethodNotAllowed("POST");

                    var rawId = remainder.Substring(0, remainder.Length - invokeSuffix.Length);
                    var id = Uri.UnescapeDataString(rawId);
                    var result = _hub.Invoke(id);
                    return HttpResponseData.Json(MapControlStatusCode(result), result, _jsonOptions);
                }

                if (remainder.EndsWith(valueSuffix, StringComparison.Ordinal))
                {
                    if (!IsMethod(method, "POST"))
                        return MethodNotAllowed("POST");

                    var rawId = remainder.Substring(0, remainder.Length - valueSuffix.Length);
                    var id = Uri.UnescapeDataString(rawId);
                    return HandleSetValue(id, body);
                }
            }

            return HttpResponseData.Error(404, "notFound", $"Route '{path}' was not found.");
        }

        private HttpResponseData HandleSetValue(string id, string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return HttpResponseData.Error(
                    400,
                    "invalidBody",
                    "Request body must be a JSON object with a 'value' property."
                );
            }

            try
            {
                using var document = JsonDocument.Parse(body!);
                if (
                    document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("value", out var valueElement)
                )
                {
                    return HttpResponseData.Error(
                        400,
                        "invalidBody",
                        "Request body must be a JSON object with a 'value' property."
                    );
                }

                var result = _hub.SetValue(id, valueElement.Clone());
                return HttpResponseData.Json(MapControlStatusCode(result), result, _jsonOptions);
            }
            catch (JsonException ex)
            {
                return HttpResponseData.Error(400, "invalidJson", ex.Message);
            }
        }

        private static int MapControlStatusCode(DebugControlResult result) =>
            result.Error switch
            {
                DebugControlError.None => 200,
                DebugControlError.NotFound => 404,
                DebugControlError.NotInteractable => 409,
                DebugControlError.OperationNotSupported => 400,
                DebugControlError.InvalidValue => 400,
                DebugControlError.OperationFailed => 500,
                _ => 500,
            };

        private static bool IsMethod(string actual, string expected) =>
            string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

        private static HttpResponseData MethodNotAllowed(string allowed) =>
            HttpResponseData.Error(405, "methodNotAllowed", $"Only {allowed} is allowed for this endpoint.");

        private sealed class PendingRequest
        {
            private readonly TaskCompletionSource<HttpResponseData> _completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            private volatile bool _cancelled;

            public PendingRequest(string method, string path, string? querySection, string? body)
            {
                Method = method;
                Path = path;
                QuerySection = querySection;
                Body = body;
            }

            public string Method { get; }

            public string Path { get; }

            public string? QuerySection { get; }

            public string? Body { get; }

            public Task<HttpResponseData> Completion => _completion.Task;

            public bool IsCancelled => _cancelled;

            public void Cancel() => _cancelled = true;

            public void Complete(HttpResponseData response) => _completion.TrySetResult(response);
        }

        private sealed class HttpResponseData
        {
            private HttpResponseData(int statusCode, string body)
            {
                StatusCode = statusCode;
                Body = body;
            }

            public int StatusCode { get; }

            public string Body { get; }

            public static HttpResponseData Json<T>(int statusCode, T payload, JsonSerializerOptions options) =>
                new(statusCode, JsonSerializer.Serialize(payload, options));

            public static HttpResponseData Error(int statusCode, string error, string errorMessage) =>
                new(statusCode, JsonSerializer.Serialize(new { error, errorMessage }, _jsonOptions));
        }
    }
}
