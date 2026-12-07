using System;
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
        private readonly object _dispatchGate = new();
        private readonly object _lifecycleGate = new();

        private HttpListener? _listener;
        private CancellationTokenSource? _cancellation;
        private Task? _acceptLoop;
        private bool _disposed;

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
            var (acceptLoop, cancellation) = BeginShutdown();
            if (acceptLoop is not null)
            {
                try
                {
                    acceptLoop.Wait(TimeSpan.FromSeconds(2));
                }
                catch (AggregateException) { }
            }

            cancellation?.Dispose();
        }

        public ValueTask DisposeAsync() => StopAsync();

        public async ValueTask StopAsync(CancellationToken cancellationToken = default)
        {
            var (acceptLoop, cancellation) = BeginShutdown();
            try
            {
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
                cancellation?.Dispose();
            }
        }

        private (Task? AcceptLoop, CancellationTokenSource? Cancellation) BeginShutdown()
        {
            HttpListener? listener;
            CancellationTokenSource? cancellation;
            Task? acceptLoop;

            lock (_lifecycleGate)
            {
                if (_disposed)
                    return (null, null);

                _disposed = true;
                listener = _listener;
                cancellation = _cancellation;
                acceptLoop = _acceptLoop;
                _listener = null;
                _cancellation = null;
                _acceptLoop = null;
            }

            try
            {
                cancellation?.Cancel();
            }
            catch (ObjectDisposedException) { }

            try
            {
                listener?.Stop();
                listener?.Close();
            }
            catch (ObjectDisposedException) { }
            catch (HttpListenerException) { }

            while (_queue.TryDequeue(out var pending))
            {
                pending.Complete(
                    HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                );
            }

            return (acceptLoop, cancellation);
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

                _ = Task.Run(() => HandleContextAsync(context, cancellationToken), CancellationToken.None);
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
                await context
                    .Response.OutputStream.WriteAsync(payloadBytes.AsMemory(), serverCancellation)
                    .ConfigureAwait(false);
                context.Response.Close();
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (IOException) { }
        }

        private async Task<HttpResponseData> ProcessRequestAsync(
            HttpListenerRequest request,
            CancellationToken serverCancellation
        )
        {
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
                var (ok, text, errorResponse) = await TryReadBodyAsync(request).ConfigureAwait(false);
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

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverCancellation);
            timeoutCts.CancelAfter(_options.RequestTimeout);
            var timeoutTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);

            var completed = await Task.WhenAny(pending.Completion, timeoutTask).ConfigureAwait(false);
            if (completed == pending.Completion)
            {
                return await pending.Completion.ConfigureAwait(false);
            }

            pending.Cancel();
            return serverCancellation.IsCancellationRequested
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
            if (header is null || !header.StartsWith("Bearer ", StringComparison.Ordinal))
                return false;

            var actualToken = header.Substring("Bearer ".Length);
            return FixedTimeEquals(actualToken, expectedToken!);
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a.Length != b.Length)
                return false;

            var diff = 0;
            for (var i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0;
        }

        private async Task<(bool Ok, string? Body, HttpResponseData? Error)> TryReadBodyAsync(
            HttpListenerRequest request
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

            using var memory = new MemoryStream();
            var buffer = new byte[ReadBufferSize];
            var total = 0;
            while (true)
            {
                var read = await request.InputStream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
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

            var encoding = request.ContentEncoding ?? _utf8NoBom;
            return (true, encoding.GetString(memory.ToArray()), null);
        }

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
                        sectionCount = _hub.Sections.Sections.Count,
                        controlCount = _hub.Controls.Controls.Count,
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

                var result = _hub.SetValue(id, valueElement);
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
