using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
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
        private int _activeRequests;
        private int _queuedRequests;
        private volatile bool _disposed;

        public DebugHttpServer(DebugHub hub, DebugHttpOptions? options = null)
        {
            _hub = hub ?? throw new ArgumentNullException(nameof(hub));
            var source = options ?? new DebugHttpOptions();
            source.Validate();
            _options = source.Clone();
        }

        public bool IsRunning
        {
            get
            {
                lock (_lifecycleGate)
                {
                    if (_disposed || _listener is null)
                        return false;

                    try
                    {
                        return _listener.IsListening;
                    }
                    catch (ObjectDisposedException)
                    {
                        return false;
                    }
                }
            }
        }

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
                CancellationTokenSource? cancellation = null;
                try
                {
                    var baseHost = DebugHttpOptions.FormatHostForBaseUri(_options.Host);
                    var baseUri = new Uri($"http://{baseHost}:{port}/");
                    cancellation = new CancellationTokenSource();
                    var acceptLoop = Task.Run(() => AcceptLoopAsync(listener, cancellation.Token));

                    _listener = listener;
                    BoundPort = port;
                    BaseUri = baseUri;
                    _cancellation = cancellation;
                    _acceptLoop = acceptLoop;
                }
                catch
                {
                    cancellation?.Dispose();
                    StopAndCloseListenerSafe(listener);
                    _listener = null;
                    _cancellation = null;
                    _acceptLoop = null;
                    BoundPort = 0;
                    BaseUri = null;
                    throw;
                }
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
                if (!pending.TryBeginDispatch())
                    continue;

                Interlocked.Decrement(ref _queuedRequests);
                var response = DispatchSafe(pending.Method, pending.Path, pending.QuerySectionValues, pending.Body);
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
                if (pending.TryCancel())
                {
                    Interlocked.Decrement(ref _queuedRequests);
                }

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
            var prefixHost = DebugHttpOptions.FormatHostForListenerPrefix(_options.Host);
            if (_options.Port > 0)
            {
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add($"http://{prefixHost}:{_options.Port}/");
                    listener.Start();
                    return (listener, _options.Port);
                }
                catch
                {
                    listener.Close();
                    throw;
                }
            }

            Exception? lastError = null;
            for (var attempt = 0; attempt < MaxPortRetryCount; attempt++)
            {
                var port = AllocateEphemeralPort(_options.Host);
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://{prefixHost}:{port}/");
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

        private static int AllocateEphemeralPort(string host)
        {
            var probeAddress =
                DebugHttpOptions.TryParseHostIpAddress(host, out var ip)
                && ip.AddressFamily == AddressFamily.InterNetworkV6
                    ? IPAddress.IPv6Loopback
                    : IPAddress.Loopback;

            var probe = new TcpListener(probeAddress, 0);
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
                var completion = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _inFlight[handlerId] = completion.Task;
                _ = Task.Run(
                    () => HandleContextTrackedAsync(handlerId, context, completion, cancellationToken),
                    CancellationToken.None
                );
            }
        }

        private async Task HandleContextTrackedAsync(
            int handlerId,
            HttpListenerContext context,
            TaskCompletionSource<object?> completion,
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
                completion.TrySetResult(null);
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
                if (response.Headers is not null)
                {
                    foreach (var header in response.Headers)
                    {
                        context.Response.Headers[header.Key] = header.Value;
                    }
                }
                context.Response.ContentLength64 = payloadBytes.Length;
                // シャットダウン時の 503 応答自体が serverCancellation で中断されないよう CancellationToken.None で書き込む
                await context
                    .Response.OutputStream.WriteAsync(payloadBytes.AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
                context.Response.Close();
            }
            catch (Exception ex)
                when (ex
                        is HttpListenerException
                            or ObjectDisposedException
                            or OperationCanceledException
                            or IOException
                            or InvalidOperationException
                )
            {
                AbortResponseSafe(context.Response);
            }
        }

        private static void AbortResponseSafe(HttpListenerResponse response)
        {
            try
            {
                response.Abort();
            }
            catch (Exception)
            {
                try
                {
                    response.Close();
                }
                catch (Exception) { }
            }
        }

        private async Task<HttpResponseData> ProcessRequestAsync(
            HttpListenerRequest request,
            CancellationToken serverCancellation
        )
        {
            var active = Interlocked.Increment(ref _activeRequests);
            if (active > _options.MaxConcurrentRequests)
            {
                Interlocked.Decrement(ref _activeRequests);
                return HttpResponseData.Error(
                    503,
                    "serviceUnavailable",
                    "Debug HTTP server has reached its maximum concurrent request limit."
                );
            }

            try
            {
                return await ProcessRequestCoreAsync(request, serverCancellation).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _activeRequests);
            }
        }

        private async Task<HttpResponseData> ProcessRequestCoreAsync(
            HttpListenerRequest request,
            CancellationToken serverCancellation
        )
        {
            if (_disposed || serverCancellation.IsCancellationRequested)
            {
                return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
            }

            if (request.Headers["Origin"] is not null)
            {
                return HttpResponseData.Error(403, "forbidden", "Cross-origin requests are not allowed.");
            }

            if (!IsAllowedHostHeader(request.Headers["Host"]))
            {
                return HttpResponseData.Error(403, "forbidden", "Host header does not match the bound host.");
            }

            if (!IsAuthorized(request))
            {
                return HttpResponseData.Error(
                    401,
                    "unauthorized",
                    "Missing or invalid bearer token.",
                    new KeyValuePair<string, string>("WWW-Authenticate", "Bearer")
                );
            }

            var method = request.HttpMethod ?? "GET";
            var path = request.Url?.AbsolutePath ?? "/";
            var querySectionValues = request.QueryString.GetValues("section");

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
                    return DispatchSafe(method, path, querySectionValues, body);
                }
            }

            var queued = Interlocked.Increment(ref _queuedRequests);
            if (queued > _options.MaxQueuedRequests)
            {
                Interlocked.Decrement(ref _queuedRequests);
                return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server request queue is full.");
            }

            var pending = new PendingRequest(method, path, querySectionValues, body);
            _queue.Enqueue(pending);
            if (_disposed || serverCancellation.IsCancellationRequested)
            {
                if (pending.TryCancel())
                {
                    Interlocked.Decrement(ref _queuedRequests);
                    return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
                }

                return await pending.Completion.ConfigureAwait(false);
            }

            CancellationTokenSource timeoutCts;
            try
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverCancellation);
            }
            catch (ObjectDisposedException)
            {
                if (pending.TryCancel())
                {
                    Interlocked.Decrement(ref _queuedRequests);
                    return HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.");
                }

                return await pending.Completion.ConfigureAwait(false);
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

            if (pending.TryCancel())
            {
                Interlocked.Decrement(ref _queuedRequests);
                return _disposed || serverCancellation.IsCancellationRequested
                    ? HttpResponseData.Error(503, "serviceUnavailable", "Debug HTTP server is shutting down.")
                    : HttpResponseData.Error(
                        504,
                        "timeout",
                        "Timed out waiting for the host main thread to pump debug requests."
                    );
            }

            return await pending.Completion.ConfigureAwait(false);
        }

        private bool IsAllowedHostHeader(string? hostHeader)
        {
            if (hostHeader is null)
                return true;

            if (!TryExtractHostFromHeader(hostHeader, out var headerHost))
                return false;

            if (DebugHttpOptions.IsWildcardHost(_options.Host))
                return true;

            if (AreEquivalentHosts(headerHost, _options.Host))
                return true;

            return DebugHttpOptions.IsLoopbackHost(_options.Host) && DebugHttpOptions.IsLoopbackHost(headerHost);
        }

        private static bool TryExtractHostFromHeader(string hostHeader, out string host)
        {
            host = string.Empty;
            if (
                string.IsNullOrWhiteSpace(hostHeader)
                || !string.Equals(hostHeader, hostHeader.Trim(), StringComparison.Ordinal)
            )
                return false;

            if (hostHeader.IndexOfAny(DebugHttpOptions.InvalidHostChars) >= 0)
                return false;

            if (hostHeader[0] == '[')
            {
                var closeIndex = hostHeader.IndexOf(']');
                if (closeIndex <= 1)
                    return false;

                var candidate = hostHeader.Substring(0, closeIndex + 1);
                if (!DebugHttpOptions.TryParseHostIpAddress(candidate, out _))
                    return false;

                if (closeIndex < hostHeader.Length - 1)
                {
                    if (hostHeader[closeIndex + 1] != ':')
                        return false;
                    var portPart = hostHeader.Substring(closeIndex + 2);
                    if (!int.TryParse(portPart, out var port) || port < 1 || port > 65535)
                        return false;
                }

                host = candidate;
                return true;
            }

            var colonIndex = hostHeader.IndexOf(':');
            if (colonIndex >= 0)
            {
                if (hostHeader.IndexOf(':', colonIndex + 1) >= 0)
                    return false;

                var portPart = hostHeader.Substring(colonIndex + 1);
                if (!int.TryParse(portPart, out var port) || port < 1 || port > 65535)
                    return false;

                host = hostHeader.Substring(0, colonIndex);
            }
            else
            {
                host = hostHeader;
            }

            return host.Length > 0;
        }

        private static bool AreEquivalentHosts(string left, string right)
        {
            if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
                return true;

            return DebugHttpOptions.TryParseHostIpAddress(left, out var leftIp)
                && DebugHttpOptions.TryParseHostIpAddress(right, out var rightIp)
                && leftIp.Equals(rightIp);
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
            var bytesA = _utf8NoBom.GetBytes(a);
            var bytesB = _utf8NoBom.GetBytes(b);
            using var sha256 = SHA256.Create();
            var hashA = sha256.ComputeHash(bytesA);
            var hashB = sha256.ComputeHash(bytesB);
            return CryptographicOperations.FixedTimeEquals(hashA, hashB);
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

        private HttpResponseData DispatchSafe(string method, string path, string[]? querySectionValues, string? body)
        {
            try
            {
                return Dispatch(method, path, querySectionValues, body);
            }
            catch (Exception ex)
            {
                return HttpResponseData.Error(500, "internalError", ex.Message);
            }
        }

        private HttpResponseData Dispatch(string method, string path, string[]? querySectionValues, string? body)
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

                if (querySectionValues is not null)
                {
                    if (querySectionValues.Length > 1)
                    {
                        return HttpResponseData.Error(
                            400,
                            "invalidQuery",
                            "Query parameter 'section' must not be specified more than once."
                        );
                    }

                    var querySection = querySectionValues.Length == 1 ? querySectionValues[0] : null;
                    if (string.IsNullOrWhiteSpace(querySection))
                    {
                        return HttpResponseData.Error(
                            400,
                            "invalidQuery",
                            "Query parameter 'section' must not be empty."
                        );
                    }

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
                if (string.IsNullOrWhiteSpace(name))
                    return HttpResponseData.Error(404, "notFound", "Section name must not be empty.");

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
                    if (string.IsNullOrWhiteSpace(id))
                        return HttpResponseData.Error(404, "notFound", "Control id must not be empty.");

                    var result = _hub.Invoke(id);
                    return HttpResponseData.Json(MapControlStatusCode(result), result, _jsonOptions);
                }

                if (remainder.EndsWith(valueSuffix, StringComparison.Ordinal))
                {
                    if (!IsMethod(method, "POST"))
                        return MethodNotAllowed("POST");

                    var rawId = remainder.Substring(0, remainder.Length - valueSuffix.Length);
                    var id = Uri.UnescapeDataString(rawId);
                    if (string.IsNullOrWhiteSpace(id))
                        return HttpResponseData.Error(404, "notFound", "Control id must not be empty.");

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
            HttpResponseData.Error(
                405,
                "methodNotAllowed",
                $"Only {allowed} is allowed for this endpoint.",
                new KeyValuePair<string, string>("Allow", allowed)
            );

        private sealed class PendingRequest
        {
            private const int StatePending = 0;
            private const int StateRunning = 1;
            private const int StateCancelled = 2;

            private readonly TaskCompletionSource<HttpResponseData> _completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            private int _state = StatePending;
            private string? _body;

            public PendingRequest(string method, string path, string[]? querySectionValues, string? body)
            {
                Method = method;
                Path = path;
                QuerySectionValues = querySectionValues;
                _body = body;
            }

            public string Method { get; }

            public string Path { get; }

            public string[]? QuerySectionValues { get; }

            public string? Body => Volatile.Read(ref _body);

            public Task<HttpResponseData> Completion => _completion.Task;

            public bool TryBeginDispatch() =>
                Interlocked.CompareExchange(ref _state, StateRunning, StatePending) == StatePending;

            public bool TryCancel()
            {
                if (Interlocked.CompareExchange(ref _state, StateCancelled, StatePending) != StatePending)
                    return false;

                Volatile.Write(ref _body, null);
                return true;
            }

            public void Complete(HttpResponseData response)
            {
                Volatile.Write(ref _body, null);
                _completion.TrySetResult(response);
            }
        }

        private sealed class HttpResponseData
        {
            private HttpResponseData(int statusCode, string body, KeyValuePair<string, string>[]? headers = null)
            {
                StatusCode = statusCode;
                Body = body;
                Headers = headers;
            }

            public int StatusCode { get; }

            public string Body { get; }

            public KeyValuePair<string, string>[]? Headers { get; }

            public static HttpResponseData Json<T>(int statusCode, T payload, JsonSerializerOptions options) =>
                new(statusCode, JsonSerializer.Serialize(payload, options));

            public static HttpResponseData Error(
                int statusCode,
                string error,
                string errorMessage,
                params KeyValuePair<string, string>[] headers
            ) =>
                new(
                    statusCode,
                    JsonSerializer.Serialize(new { error, errorMessage }, _jsonOptions),
                    headers.Length > 0 ? headers : null
                );
        }
    }
}
