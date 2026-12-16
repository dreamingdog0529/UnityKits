using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http
{
    public sealed class DebugHttpServerBuilder
    {
        public const string DefaultBindAddress = "http://127.0.0.1:0/";
        public const int DefaultMaxQueuedRequests = 64;
        public const int DefaultMaxRequestBodyBytes = 1024 * 1024;
        public const int DefaultMaxRequestsPerStep = 16;
        public const int DefaultRequestTimeoutSeconds = 15;

        private readonly SignalHost _host;
        private string _bindAddress = DefaultBindAddress;
        private string? _bearerToken;
        private bool _allowNonLoopback;
        private bool _autoDispatch = true;
        private string? _connectionFilePath;
        private int _maxQueuedRequests = DefaultMaxQueuedRequests;
        private int _maxRequestBodyBytes = DefaultMaxRequestBodyBytes;
        private int _maxRequestsPerStep = DefaultMaxRequestsPerStep;
        private TimeSpan _requestTimeout = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);
        private Func<SignalHost>? _replayHostFactory;
        private int? _authFailureLimitAttempts;
        private TimeSpan? _authFailureLimitWindow;

        internal DebugHttpServerBuilder(SignalHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public DebugHttpServerBuilder WithBindAddress(string bindAddress)
        {
            if (string.IsNullOrWhiteSpace(bindAddress))
            {
                throw new ArgumentException("Bind address must not be empty or whitespace.", nameof(bindAddress));
            }

            _bindAddress = bindAddress;
            return this;
        }

        /// <summary>
        /// 認証用の Bearer トークンを設定する。
        /// ローカルループバックでは未指定時の暗号学的自動生成（64 桁 hex）を基本とし、
        /// 明示指定時は強度下限を強制しないため呼び出し側の責任で管理すること。
        /// 非ループバックでは 64 桁 hex（4 種以上の文字を含む）の明示指定が必須。
        /// </summary>
        public DebugHttpServerBuilder WithBearerToken(string? bearerToken)
        {
            if (bearerToken is not null && string.IsNullOrWhiteSpace(bearerToken))
            {
                throw new ArgumentException("Bearer token must not be whitespace.", nameof(bearerToken));
            }

            _bearerToken = bearerToken;
            return this;
        }

        public DebugHttpServerBuilder WithAllowNonLoopback(bool allowNonLoopback = true)
        {
            _allowNonLoopback = allowNonLoopback;
            return this;
        }

        public DebugHttpServerBuilder WithAutoDispatch(bool autoDispatch = true)
        {
            _autoDispatch = autoDispatch;
            return this;
        }

        public DebugHttpServerBuilder WithConnectionFile(string? path)
        {
            if (path is not null && string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be whitespace.", nameof(path));
            }

            _connectionFilePath = path;
            return this;
        }

        /// <summary>
        /// ユーザー専用ディレクトリ配下の既定パス（<see cref="DebugConnectionFile.GetDefaultFilePath"/>）へ接続ファイルを出力する
        /// </summary>
        public DebugHttpServerBuilder WithDefaultConnectionFile() =>
            WithConnectionFile(DebugConnectionFile.GetDefaultFilePath());

        public DebugHttpServerBuilder WithMaxQueuedRequests(int maxQueuedRequests)
        {
            if (maxQueuedRequests < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxQueuedRequests),
                    maxQueuedRequests,
                    "Must be at least 1."
                );
            }

            _maxQueuedRequests = maxQueuedRequests;
            return this;
        }

        public DebugHttpServerBuilder WithMaxRequestBodyBytes(int maxRequestBodyBytes)
        {
            if (maxRequestBodyBytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestBodyBytes),
                    maxRequestBodyBytes,
                    "Must be at least 1."
                );
            }

            _maxRequestBodyBytes = maxRequestBodyBytes;
            return this;
        }

        public DebugHttpServerBuilder WithMaxRequestsPerStep(int maxRequestsPerStep)
        {
            if (maxRequestsPerStep < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestsPerStep),
                    maxRequestsPerStep,
                    "Must be at least 1."
                );
            }

            _maxRequestsPerStep = maxRequestsPerStep;
            return this;
        }

        public DebugHttpServerBuilder WithRequestTimeout(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
            }

            _requestTimeout = timeout;
            return this;
        }

        public DebugHttpServerBuilder WithReplayHostFactory(Func<SignalHost>? replayHostFactory)
        {
            _replayHostFactory = replayHostFactory;
            return this;
        }

        /// <summary>
        /// リスナー全体単位での認証失敗回数制限を設定する。
        /// 送信元ごとではなくリスナー全体でカウントするため、上限に達すると窓期間中は正規利用者にも 429 Too Many Requests が返る。
        /// </summary>
        public DebugHttpServerBuilder WithAuthFailureLimit(int attempts, TimeSpan window)
        {
            if (attempts < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(attempts), attempts, "Must be at least 1.");
            }

            if (window <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(window), window, "Window must be positive.");
            }

            if (!DebugHttpServer.TryConvertWindowToStopwatchTicks(window, out _))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(window),
                    window,
                    "Window exceeds supported monotonic timer range."
                );
            }

            _authFailureLimitAttempts = attempts;
            _authFailureLimitWindow = window;
            return this;
        }

        public DebugHttpServer Build()
        {
            var bindUri = DebugHttpServer.ValidateBindAddress(
                _bindAddress,
                _allowNonLoopback,
                _bearerToken,
                _authFailureLimitAttempts,
                _authFailureLimitWindow,
                _connectionFilePath
            );
            var token = string.IsNullOrEmpty(_bearerToken) ? DebugHttpServer.GenerateToken() : _bearerToken!;
            return new DebugHttpServer(
                _host,
                bindUri,
                token,
                _autoDispatch,
                _connectionFilePath,
                _maxQueuedRequests,
                _maxRequestBodyBytes,
                _maxRequestsPerStep,
                _requestTimeout,
                _replayHostFactory,
                _authFailureLimitAttempts,
                _authFailureLimitWindow
            );
        }
    }

    public sealed class DebugHttpServer : IDisposable, IAsyncDisposable
    {
        private const int EphemeralPortRetries = 8;
        private const int WaitTimeoutMarginSeconds = 5;
        private const int StateNotStarted = 0;
        private const int StateStarting = 1;
        private const int StateRunning = 2;
        private const int StateDisposing = 3;
        private const int StateDisposed = 4;

        private readonly SignalHost _host;
        private readonly DebugHttpRouter _router;
        private readonly Uri _configuredBindUri;
        private readonly string _token;
        private readonly bool _isLoopback;
        private readonly bool _requireHttps;
        private readonly bool _autoDispatch;
        private readonly string? _connectionFilePath;
        private readonly int _maxQueuedRequests;
        private readonly int _maxRequestBodyBytes;
        private readonly int _maxRequestsPerStep;
        private readonly TimeSpan _requestTimeout;
        private readonly int _maxConcurrentRequests;
        private readonly AuthFailureLimiter? _authFailureLimiter;

        private readonly object _lifecycleGate = new();
        private readonly object _queueGate = new();
        private readonly Queue<PendingRequest> _pendingQueue = new();
        private readonly CancellationTokenSource _shutdownCts = new();

        private HttpListener? _listener;
        private Task? _acceptLoopTask;
        private Uri? _endpoint;
        private string? _writtenConnectionFile;
        private int _activeRequests;
        private int _lifecycleState;

        public DebugHttpServer(SignalHost host)
            : this(
                host,
                ValidateBindAddress(DebugHttpServerBuilder.DefaultBindAddress, false, null, null, null, null),
                GenerateToken(),
                true,
                null,
                DebugHttpServerBuilder.DefaultMaxQueuedRequests,
                DebugHttpServerBuilder.DefaultMaxRequestBodyBytes,
                DebugHttpServerBuilder.DefaultMaxRequestsPerStep,
                TimeSpan.FromSeconds(DebugHttpServerBuilder.DefaultRequestTimeoutSeconds),
                null,
                null,
                null
            ) { }

        internal DebugHttpServer(
            SignalHost host,
            Uri bindUri,
            string token,
            bool autoDispatch,
            string? connectionFilePath,
            int maxQueuedRequests,
            int maxRequestBodyBytes,
            int maxRequestsPerStep,
            TimeSpan requestTimeout,
            Func<SignalHost>? replayHostFactory,
            int? authFailureLimitAttempts,
            TimeSpan? authFailureLimitWindow
        )
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _router = new DebugHttpRouter(host, replayHostFactory);
            _configuredBindUri = bindUri;
            _token = token;
            _isLoopback = DebugHttpClient.TryNormalizeLoopbackHost(bindUri.Host, normalizeLocalhostToIp: false, out _);
            _requireHttps =
                !_isLoopback || string.Equals(bindUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            _autoDispatch = autoDispatch;
            _connectionFilePath = connectionFilePath;
            _maxQueuedRequests = maxQueuedRequests;
            _maxRequestBodyBytes = maxRequestBodyBytes;
            _maxRequestsPerStep = maxRequestsPerStep;
            _requestTimeout = requestTimeout;
            _maxConcurrentRequests = Math.Max(maxQueuedRequests, DebugHttpServerBuilder.DefaultMaxQueuedRequests);
            _authFailureLimiter =
                authFailureLimitAttempts.HasValue && authFailureLimitWindow.HasValue
                    ? new AuthFailureLimiter(authFailureLimitAttempts.Value, authFailureLimitWindow.Value)
                    : null;
        }

        public static DebugHttpServerBuilder Create(SignalHost host) => new(host);

        public SignalHost Host => _host;

        public Uri Endpoint => _endpoint ?? throw new InvalidOperationException("Server has not been started yet.");

        public int BoundPort => _endpoint?.Port ?? 0;

        public string Token => _token;

        public string? ConnectionFilePath => _writtenConnectionFile;

        public bool IsStarted => Volatile.Read(ref _lifecycleState) == StateRunning;

        public DebugHttpServer Start()
        {
            lock (_lifecycleGate)
            {
                if (_lifecycleState >= StateDisposing)
                {
                    ThrowDisposed();
                }

                if (_lifecycleState != StateNotStarted)
                {
                    throw new InvalidOperationException("DebugHttpServer is already started.");
                }

                _lifecycleState = StateStarting;
            }

            HttpListener? listener = null;
            string? writtenConnectionFile = null;
            try
            {
                var (startedListener, endpoint) = StartListener(_configuredBindUri);
                listener = startedListener;

                // Abort startup before publishing external artifacts if Dispose transitioned the server mid-start.
                if (IsDisposingOrDisposed())
                {
                    ThrowDisposed();
                }

                if (!string.IsNullOrEmpty(_connectionFilePath))
                {
                    var info = new DebugConnectionInfo
                    {
                        ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
#if NET5_0_OR_GREATER
                        ProcessId = Environment.ProcessId,
#else
                        ProcessId = Process.GetCurrentProcess().Id,
#endif
                        Url = endpoint.AbsoluteUri,
                        Port = endpoint.Port,
                        Token = _token,
                        StartedAtUtc = _host.TimeProvider.GetUtcNow(),
                    };
                    DebugConnectionFile.Write(_connectionFilePath!, info);
                    writtenConnectionFile = _connectionFilePath;
                }

                lock (_lifecycleGate)
                {
                    if (_lifecycleState != StateStarting)
                    {
                        ThrowDisposed();
                    }

                    var activeListener = listener!;
                    _listener = activeListener;
                    _endpoint = endpoint;
                    _writtenConnectionFile = writtenConnectionFile;
                    _acceptLoopTask = Task.Run(() => AcceptLoopAsync(activeListener, _shutdownCts.Token));
                    _lifecycleState = StateRunning;
                    listener = null;
                    writtenConnectionFile = null;
                }

                return this;
            }
            catch
            {
                // Clean up local resources before releasing the Starting state so another Start cannot race cleanup.
                CleanupResources(listener, writtenConnectionFile);
                lock (_lifecycleGate)
                {
                    if (_lifecycleState == StateStarting)
                    {
                        _lifecycleState = StateNotStarted;
                    }
                }

                throw;
            }
        }

        public int ProcessPendingRequests(int? maxCount = null)
        {
            if (maxCount.HasValue && maxCount.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), maxCount.Value, "Must be at least 1.");
            }

            if (IsDisposingOrDisposed())
            {
                return 0;
            }

            var limit = maxCount ?? _maxRequestsPerStep;
            var processed = 0;

            while (processed < limit && !IsDisposingOrDisposed())
            {
                PendingRequest? next;
                lock (_queueGate)
                {
                    next = _pendingQueue.Count > 0 ? _pendingQueue.Dequeue() : null;
                }

                if (next is null)
                {
                    break;
                }

                processed++;
                if (next.CancellationToken.IsCancellationRequested)
                {
                    next.Complete(DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out."));
                    continue;
                }

                DispatchPendingOnCallerThread(next);
            }

            return processed;
        }

        public async ValueTask DisposeAsync()
        {
            if (!BeginShutdown(out var acceptLoopTask))
            {
                return;
            }

            if (acceptLoopTask is not null)
            {
                try
                {
                    await Task.WhenAny(acceptLoopTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore cancellation/listener teardown exceptions during shutdown.
                }
            }

            FinishShutdown();
        }

        public void Dispose()
        {
            if (!BeginShutdown(out var acceptLoopTask))
            {
                return;
            }

            try
            {
                acceptLoopTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
                // Ignore cancellation/listener teardown exceptions during shutdown.
            }

            FinishShutdown();
        }

        private bool BeginShutdown(out Task? acceptLoopTask)
        {
            HttpListener? listener;
            string? writtenConnectionFile;
            lock (_lifecycleGate)
            {
                if (_lifecycleState >= StateDisposing)
                {
                    acceptLoopTask = null;
                    return false;
                }

                _lifecycleState = StateDisposing;
                listener = _listener;
                _listener = null;
                writtenConnectionFile = _writtenConnectionFile;
                _writtenConnectionFile = null;
                acceptLoopTask = _acceptLoopTask;
                _acceptLoopTask = null;
            }

            _shutdownCts.Cancel();

            List<PendingRequest> remaining;
            lock (_queueGate)
            {
                remaining = new List<PendingRequest>(_pendingQueue);
                _pendingQueue.Clear();
            }

            for (var i = 0; i < remaining.Count; i++)
            {
                remaining[i].Complete(DebugHttpRouteResponse.Error(503, "ServerDisposed", "Server is shutting down."));
            }

            CleanupResources(listener, writtenConnectionFile);
            return true;
        }

        private void FinishShutdown()
        {
            _shutdownCts.Dispose();
            lock (_lifecycleGate)
            {
                _lifecycleState = StateDisposed;
            }
        }

        internal static Uri ValidateBindAddress(
            string bindAddress,
            bool allowNonLoopback,
            string? bearerToken,
            int? authFailureLimitAttempts,
            TimeSpan? authFailureLimitWindow,
            string? connectionFilePath
        )
        {
            if (!Uri.TryCreate(bindAddress, UriKind.Absolute, out var uri))
            {
                // Omit raw input because malformed strings may include embedded credentials.
                throw new ArgumentException("Invalid bind address format.", nameof(bindAddress));
            }

            if (
                !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || !string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal)
            )
            {
                throw new ArgumentException(
                    "Bind address must be a root URI without userinfo, query, or fragment.",
                    nameof(bindAddress)
                );
            }

            var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            if (!isHttp && !isHttps)
            {
                throw new ArgumentException("Only 'http' and 'https' schemes are supported.", nameof(bindAddress));
            }

            if (string.IsNullOrWhiteSpace(uri.Host) || DebugHttpClient.IsWildcardHost(uri.Host))
            {
                throw new ArgumentException("Wildcard bind addresses are not allowed.", nameof(bindAddress));
            }

            var isLoopback = DebugHttpClient.TryNormalizeLoopbackHost(
                uri.Host,
                normalizeLocalhostToIp: isHttp,
                out var normalizedLoopbackHost
            );
            if (!isLoopback)
            {
                if (!allowNonLoopback)
                {
                    throw new ArgumentException(
                        "Non-loopback bind address requires WithAllowNonLoopback(true).",
                        nameof(bindAddress)
                    );
                }

                if (!isHttps)
                {
                    throw new ArgumentException(
                        "Non-loopback bind address requires 'https' scheme. Plaintext HTTP is only allowed on loopback.",
                        nameof(bindAddress)
                    );
                }

                if (uri.Port < 1 || uri.Port > 65535)
                {
                    throw new ArgumentException(
                        "Non-loopback bind address requires an explicit fixed port (1-65535).",
                        nameof(bindAddress)
                    );
                }

                if (!IsStrongRemoteToken(bearerToken))
                {
                    throw new ArgumentException(
                        "Non-loopback bind address requires an explicit 64-character hexadecimal bearer token.",
                        nameof(bearerToken)
                    );
                }

                if (
                    !authFailureLimitAttempts.HasValue
                    || authFailureLimitAttempts.Value < 1
                    || !authFailureLimitWindow.HasValue
                    || authFailureLimitWindow.Value <= TimeSpan.Zero
                )
                {
                    throw new ArgumentException(
                        "Non-loopback bind address requires WithAuthFailureLimit to be configured.",
                        nameof(authFailureLimitAttempts)
                    );
                }

                if (!TryConvertWindowToStopwatchTicks(authFailureLimitWindow.Value, out _))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(authFailureLimitWindow),
                        authFailureLimitWindow.Value,
                        "Window exceeds supported monotonic timer range."
                    );
                }

                if (!string.IsNullOrEmpty(connectionFilePath))
                {
                    throw new ArgumentException(
                        "Connection files are restricted to local loopback servers.",
                        nameof(connectionFilePath)
                    );
                }

                return uri;
            }

            if (uri.Port < 0 || uri.Port > 65535)
            {
                throw new ArgumentException("Bind address port is out of range.", nameof(bindAddress));
            }

            var scheme = isHttps ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
            return new Uri(FormatPrefix(scheme, normalizedLoopbackHost, uri.Port), UriKind.Absolute);
        }

        internal static bool TryConvertWindowToStopwatchTicks(TimeSpan window, out long windowTicks)
        {
            if (window <= TimeSpan.Zero)
            {
                windowTicks = 0;
                return false;
            }

            // Cap at half of Int64.MaxValue so elapsed tick subtraction never overflows on long-running processes.
            const double maxSupportedTicks = long.MaxValue / 2d;
            var rawTicks = Math.Ceiling(window.TotalSeconds * Stopwatch.Frequency);
            if (double.IsNaN(rawTicks) || double.IsInfinity(rawTicks) || rawTicks <= 0d || rawTicks > maxSupportedTicks)
            {
                windowTicks = 0;
                return false;
            }

            windowTicks = Math.Max(1L, (long)rawTicks);
            return true;
        }

        internal static bool IsStrongRemoteToken(string? token)
        {
            if (string.IsNullOrEmpty(token) || token!.Length != 64)
            {
                return false;
            }

            var seenMask = 0;
            var distinctCount = 0;
            for (var i = 0; i < token.Length; i++)
            {
                var c = token[i];
                int nibble;
                if (c >= '0' && c <= '9')
                {
                    nibble = c - '0';
                }
                else if (c >= 'a' && c <= 'f')
                {
                    nibble = c - 'a' + 10;
                }
                else if (c >= 'A' && c <= 'F')
                {
                    nibble = c - 'A' + 10;
                }
                else
                {
                    return false;
                }

                var bit = 1 << nibble;
                if ((seenMask & bit) == 0)
                {
                    seenMask |= bit;
                    distinctCount++;
                }
            }

            return distinctCount >= 4;
        }

        internal static string GenerateToken()
        {
            var bytes = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            var sb = new StringBuilder(bytes.Length * 2);
            for (var i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        private void DispatchPendingOnCallerThread(PendingRequest pending)
        {
            Task<DebugHttpRouteResponse> routeTask;
            try
            {
                routeTask = _router.RouteAsync(
                    pending.Method,
                    pending.Path,
                    pending.Query,
                    pending.Body,
                    pending.CancellationToken,
                    _shutdownCts.Token
                );
            }
            catch (OperationCanceledException)
            {
                pending.Complete(DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out."));
                return;
            }
            catch (Exception ex)
            {
                pending.Complete(DebugHttpRouteResponse.Error(500, "InternalError", ex.Message));
                return;
            }

            if (routeTask.IsCompleted)
            {
                CompletePendingFromTask(pending, routeTask);
            }
            else
            {
                _ = routeTask.ContinueWith(
                    static (t, state) => CompletePendingFromTask((PendingRequest)state!, t),
                    pending,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
            }
        }

        private static void CompletePendingFromTask(PendingRequest pending, Task<DebugHttpRouteResponse> task)
        {
            if (task.IsCanceled)
            {
                pending.Complete(DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out."));
            }
            else if (task.IsFaulted)
            {
                var ex = task.Exception?.GetBaseException();
                pending.Complete(
                    DebugHttpRouteResponse.Error(500, "InternalError", ex?.Message ?? "Unexpected server error.")
                );
            }
            else
            {
                pending.Complete(task.Result);
            }
        }

        private async Task AcceptLoopAsync(HttpListener listener, CancellationToken shutdownToken)
        {
            while (!shutdownToken.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (HttpListenerException) when (!shutdownToken.IsCancellationRequested && listener.IsListening)
                {
                    continue;
                }
                catch (HttpListenerException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception) when (shutdownToken.IsCancellationRequested || !listener.IsListening)
                {
                    break;
                }

                if (Interlocked.Increment(ref _activeRequests) > _maxConcurrentRequests)
                {
                    Interlocked.Decrement(ref _activeRequests);
                    _ = Task.Run(
                        async () =>
                        {
                            try
                            {
                                await WriteResponseAsync(
                                        context.Response,
                                        DebugHttpRouteResponse.Error(
                                            503,
                                            "ServerBusy",
                                            $"Concurrent request limit ({_maxConcurrentRequests}) exceeded."
                                        ),
                                        shutdownToken
                                    )
                                    .ConfigureAwait(false);
                            }
                            catch (HttpListenerException) { }
                            catch (ObjectDisposedException) { }
                            catch (OperationCanceledException) { }
                        },
                        CancellationToken.None
                    );
                    continue;
                }

                _ = Task.Run(
                    async () =>
                    {
                        try
                        {
                            await HandleContextAsync(context, shutdownToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            Interlocked.Decrement(ref _activeRequests);
                        }
                    },
                    CancellationToken.None
                );
            }
        }

        private async Task HandleContextAsync(HttpListenerContext context, CancellationToken shutdownToken)
        {
            try
            {
                var request = context.Request;
                var path = request.Url?.AbsolutePath ?? "/";
                var query = request.Url?.Query ?? string.Empty;

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
                var effectiveTimeout = ResolveRequestTimeout(path);
                timeoutCts.CancelAfter(effectiveTimeout);

                if (!ValidateSecurityHeaders(request, out var securityError))
                {
                    await WriteResponseAsync(context.Response, securityError, shutdownToken).ConfigureAwait(false);
                    return;
                }

                var (body, bodyError) = await ReadBodyAsync(request, timeoutCts.Token).ConfigureAwait(false);
                if (bodyError.HasValue)
                {
                    await WriteResponseAsync(context.Response, bodyError.Value, shutdownToken).ConfigureAwait(false);
                    return;
                }

                DebugHttpRouteResponse response;
                if (_autoDispatch)
                {
                    response = await DispatchAutoAsync(
                            request.HttpMethod,
                            path,
                            query,
                            body,
                            timeoutCts.Token,
                            shutdownToken
                        )
                        .ConfigureAwait(false);
                }
                else
                {
                    response = await DispatchQueuedAsync(
                            request.HttpMethod,
                            path,
                            query,
                            body,
                            timeoutCts.Token,
                            shutdownToken
                        )
                        .ConfigureAwait(false);
                }

                await WriteResponseAsync(context.Response, response, shutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!shutdownToken.IsCancellationRequested)
            {
                try
                {
                    await WriteResponseAsync(
                            context.Response,
                            DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out."),
                            shutdownToken
                        )
                        .ConfigureAwait(false);
                }
                catch (HttpListenerException) { }
                catch (ObjectDisposedException) { }
                catch (OperationCanceledException) { }
            }
            catch (OperationCanceledException)
            {
                TryAbortResponse(context.Response);
            }
            catch (HttpListenerException)
            {
                // Client disconnected before response completed.
            }
            catch (ObjectDisposedException)
            {
                // Server disposed during response write.
            }
        }

        private TimeSpan ResolveRequestTimeout(string path)
        {
            if (string.Equals(path, "/v1/wait", StringComparison.Ordinal))
            {
                var waitFloor =
                    TimeSpan.FromMilliseconds(DebugHttpRouter.MaxWaitTimeoutMs)
                    + TimeSpan.FromSeconds(WaitTimeoutMarginSeconds);
                return _requestTimeout > waitFloor ? _requestTimeout : waitFloor;
            }

            return _requestTimeout;
        }

        private async Task<DebugHttpRouteResponse> DispatchAutoAsync(
            string method,
            string path,
            string query,
            string body,
            CancellationToken requestToken,
            CancellationToken shutdownToken
        )
        {
            try
            {
                return await _router
                    .RouteAsync(method, path, query, body, requestToken, shutdownToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return shutdownToken.IsCancellationRequested
                    ? DebugHttpRouteResponse.Error(503, "ServerDisposed", "Server is shutting down.")
                    : DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out.");
            }
            catch (Exception ex)
            {
                return DebugHttpRouteResponse.Error(500, "InternalError", ex.Message);
            }
        }

        private async Task<DebugHttpRouteResponse> DispatchQueuedAsync(
            string method,
            string path,
            string query,
            string body,
            CancellationToken requestToken,
            CancellationToken shutdownToken
        )
        {
            var pending = new PendingRequest(method, path, query, body, requestToken);
            lock (_queueGate)
            {
                if (IsDisposingOrDisposed())
                {
                    return DebugHttpRouteResponse.Error(503, "ServerDisposed", "Server is shutting down.");
                }

                if (_pendingQueue.Count >= _maxQueuedRequests)
                {
                    return DebugHttpRouteResponse.Error(
                        503,
                        "ServerBusy",
                        $"Pending request limit ({_maxQueuedRequests}) exceeded."
                    );
                }

                _pendingQueue.Enqueue(pending);
            }

            using var reg = requestToken.Register(
                static state =>
                {
                    var (p, shutdown) = ((PendingRequest, CancellationToken))state!;
                    var resp = shutdown.IsCancellationRequested
                        ? DebugHttpRouteResponse.Error(503, "ServerDisposed", "Server is shutting down.")
                        : DebugHttpRouteResponse.Error(504, "RequestTimeout", "Request timed out.");
                    p.Complete(resp);
                },
                (pending, shutdownToken)
            );

            return await pending.Completion.ConfigureAwait(false);
        }

        private bool ValidateSecurityHeaders(HttpListenerRequest request, out DebugHttpRouteResponse error)
        {
            // Reject browser cross-origin requests unconditionally.
            if (!string.IsNullOrEmpty(request.Headers["Origin"]))
            {
                error = DebugHttpRouteResponse.Error(403, "ForbiddenOrigin", "Origin header is not allowed.");
                return false;
            }

            if (_requireHttps && !request.IsSecureConnection)
            {
                error = DebugHttpRouteResponse.Error(403, "InsecureTransport", "HTTPS connection is required.");
                return false;
            }

            var hostHeader = request.UserHostName;
            if (_isLoopback)
            {
                // Validate Host header to prevent DNS rebinding against loopback listeners.
                if (string.IsNullOrWhiteSpace(hostHeader) || !IsAllowedLoopbackHostHeader(hostHeader))
                {
                    error = DebugHttpRouteResponse.Error(403, "InvalidHost", "Host header is not allowed.");
                    return false;
                }
            }
            else if (
                string.IsNullOrWhiteSpace(hostHeader)
                || _endpoint is null
                || !IsMatchingEndpointHostHeader(hostHeader, _endpoint)
            )
            {
                error = DebugHttpRouteResponse.Error(
                    403,
                    "InvalidHost",
                    "Host header does not match listener endpoint."
                );
                return false;
            }

            if (_authFailureLimiter is not null)
            {
                if (!_authFailureLimiter.TryAcquireSlot())
                {
                    error = DebugHttpRouteResponse.Error(
                        429,
                        "TooManyRequests",
                        "Too many authentication failures. Try again later."
                    );
                    return false;
                }

                var authFailed = true;
                try
                {
                    if (IsAuthorizedRequest(request))
                    {
                        authFailed = false;
                    }
                }
                finally
                {
                    _authFailureLimiter.ReleaseSlot(authFailed);
                }

                if (authFailed)
                {
                    error = DebugHttpRouteResponse.Error(401, "Unauthorized", "Valid Bearer token is required.");
                    return false;
                }
            }
            else if (!IsAuthorizedRequest(request))
            {
                error = DebugHttpRouteResponse.Error(401, "Unauthorized", "Valid Bearer token is required.");
                return false;
            }

            error = default;
            return true;
        }

        private bool IsAuthorizedRequest(HttpListenerRequest request)
        {
            var auth = request.Headers["Authorization"];
            return !string.IsNullOrEmpty(auth)
                && auth.StartsWith("Bearer ", StringComparison.Ordinal)
                && FixedTimeEquals(auth.Substring("Bearer ".Length), _token);
        }

        private async Task<(string Body, DebugHttpRouteResponse? Error)> ReadBodyAsync(
            HttpListenerRequest request,
            CancellationToken cancellationToken
        )
        {
            if (!request.HasEntityBody)
            {
                return (string.Empty, null);
            }

            if (request.ContentLength64 > _maxRequestBodyBytes)
            {
                return (
                    string.Empty,
                    DebugHttpRouteResponse.Error(
                        413,
                        "PayloadTooLarge",
                        $"Request body exceeds limit ({_maxRequestBodyBytes} bytes)."
                    )
                );
            }

            using var ms = new MemoryStream();
            var buffer = new byte[4096];
            var total = 0;
            while (true)
            {
                var read = await request
                    .InputStream.ReadAsync(buffer.AsMemory(), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > _maxRequestBodyBytes)
                {
                    return (
                        string.Empty,
                        DebugHttpRouteResponse.Error(
                            413,
                            "PayloadTooLarge",
                            $"Request body exceeds limit ({_maxRequestBodyBytes} bytes)."
                        )
                    );
                }

                ms.Write(buffer, 0, read);
            }

            var encoding = request.ContentEncoding ?? Encoding.UTF8;
            return (encoding.GetString(ms.ToArray()), null);
        }

        private static async Task WriteResponseAsync(
            HttpListenerResponse response,
            DebugHttpRouteResponse payload,
            CancellationToken cancellationToken
        )
        {
            response.StatusCode = payload.StatusCode;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers["Cache-Control"] = "no-store";
            if (payload.StatusCode == 401)
            {
                response.Headers["WWW-Authenticate"] = "Bearer";
            }
            if (!string.IsNullOrEmpty(payload.AllowHeader))
            {
                response.Headers["Allow"] = payload.AllowHeader;
            }

            var bytes = Encoding.UTF8.GetBytes(payload.Body);
            response.ContentLength64 = bytes.Length;
            try
            {
                await response.OutputStream.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
                response.Close();
            }
            catch
            {
                TryAbortResponse(response);
                throw;
            }
        }

        private static void TryAbortResponse(HttpListenerResponse response)
        {
            try
            {
                response.Abort();
            }
            catch (ObjectDisposedException) { }
            catch (HttpListenerException) { }
        }

        private static (HttpListener Listener, Uri Endpoint) StartListener(Uri configuredUri)
        {
            var scheme = configuredUri.Scheme.ToLowerInvariant();
            var useEphemeral = configuredUri.Port == 0;
            if (!useEphemeral)
            {
                var listener = new HttpListener();
                var prefix = FormatPrefix(scheme, configuredUri.Host, configuredUri.Port);
                listener.Prefixes.Add(prefix);
                try
                {
                    listener.Start();
                    return (listener, new Uri(prefix, UriKind.Absolute));
                }
                catch
                {
                    listener.Close();
                    throw;
                }
            }

            Exception? lastError = null;
            for (var attempt = 0; attempt < EphemeralPortRetries; attempt++)
            {
                var port = AllocateEphemeralPort(configuredUri.Host);
                var listener = new HttpListener();
                var prefix = FormatPrefix(scheme, configuredUri.Host, port);
                listener.Prefixes.Add(prefix);
                try
                {
                    listener.Start();
                    return (listener, new Uri(prefix, UriKind.Absolute));
                }
                catch (HttpListenerException ex)
                {
                    lastError = ex;
                    listener.Close();
                }
            }

            throw new InvalidOperationException("Failed to bind an ephemeral loopback port.", lastError);
        }

        private static int AllocateEphemeralPort(string host)
        {
            var address =
                string.Equals(host, "::1", StringComparison.Ordinal)
                || string.Equals(host, "[::1]", StringComparison.Ordinal)
                    ? IPAddress.IPv6Loopback
                    : IPAddress.Loopback;
            var tcp = new TcpListener(address, 0);
            tcp.Start();
            try
            {
                return ((IPEndPoint)tcp.LocalEndpoint).Port;
            }
            finally
            {
                tcp.Stop();
            }
        }

        private static string FormatPrefix(string scheme, string host, int port)
        {
            var formattedHost = host.Contains(':') && (host.Length == 0 || host[0] != '[') ? $"[{host}]" : host;
            return $"{scheme}://{formattedHost}:{port.ToString(CultureInfo.InvariantCulture)}/";
        }

        private static bool IsAllowedLoopbackHostHeader(string hostHeader)
        {
            for (var i = 0; i < hostHeader.Length; i++)
            {
                var c = hostHeader[i];
                if (c == '@' || c == '/' || c == '?' || c == '#' || char.IsWhiteSpace(c))
                {
                    return false;
                }
            }

            if (Uri.TryCreate($"http://{hostHeader}/", UriKind.Absolute, out var parsed))
            {
                return string.IsNullOrEmpty(parsed.UserInfo)
                    && string.Equals(parsed.AbsolutePath, "/", StringComparison.Ordinal)
                    && string.IsNullOrEmpty(parsed.Query)
                    && string.IsNullOrEmpty(parsed.Fragment)
                    && DebugHttpClient.TryNormalizeLoopbackHost(parsed.Host, normalizeLocalhostToIp: false, out _);
            }

            return false;
        }

        private static bool IsMatchingEndpointHostHeader(string hostHeader, Uri endpoint)
        {
            for (var i = 0; i < hostHeader.Length; i++)
            {
                var c = hostHeader[i];
                if (c == '@' || c == '/' || c == '?' || c == '#' || char.IsWhiteSpace(c))
                {
                    return false;
                }
            }

            if (Uri.TryCreate($"{endpoint.Scheme}://{hostHeader}/", UriKind.Absolute, out var parsed))
            {
                return string.IsNullOrEmpty(parsed.UserInfo)
                    && string.Equals(parsed.AbsolutePath, "/", StringComparison.Ordinal)
                    && string.IsNullOrEmpty(parsed.Query)
                    && string.IsNullOrEmpty(parsed.Fragment)
                    && string.Equals(parsed.Host, endpoint.Host, StringComparison.OrdinalIgnoreCase)
                    && parsed.Port == endpoint.Port;
            }

            return false;
        }

        private static bool FixedTimeEquals(string left, string right)
        {
            var leftBytes = Encoding.UTF8.GetBytes(left);
            var rightBytes = Encoding.UTF8.GetBytes(right);
#if NET5_0_OR_GREATER
            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
#else
            var diff = leftBytes.Length ^ rightBytes.Length;
            var len = Math.Min(leftBytes.Length, rightBytes.Length);
            for (var i = 0; i < len; i++)
            {
                diff |= leftBytes[i] ^ rightBytes[i];
            }

            return diff == 0;
#endif
        }

        private void CleanupResources(HttpListener? listener, string? writtenConnectionFile)
        {
            if (listener is not null)
            {
                try
                {
                    listener.Stop();
                }
                catch (ObjectDisposedException) { }
                catch (HttpListenerException) { }

                try
                {
                    listener.Close();
                }
                catch (ObjectDisposedException) { }
            }

            if (!string.IsNullOrEmpty(writtenConnectionFile))
            {
                DebugConnectionFile.Delete(writtenConnectionFile!, _token);
            }
        }

        private bool IsDisposingOrDisposed() => Volatile.Read(ref _lifecycleState) >= StateDisposing;

        private void ThrowDisposed()
        {
#if NET7_0_OR_GREATER
            ObjectDisposedException.ThrowIf(true, this);
#else
            throw new ObjectDisposedException(nameof(DebugHttpServer));
#endif
        }

        private sealed class PendingRequest
        {
            private readonly TaskCompletionSource<DebugHttpRouteResponse> _tcs = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            public PendingRequest(
                string method,
                string path,
                string query,
                string body,
                CancellationToken cancellationToken
            )
            {
                Method = method;
                Path = path;
                Query = query;
                Body = body;
                CancellationToken = cancellationToken;
            }

            public string Method { get; }

            public string Path { get; }

            public string Query { get; }

            public string Body { get; }

            public CancellationToken CancellationToken { get; }

            public Task<DebugHttpRouteResponse> Completion => _tcs.Task;

            public void Complete(DebugHttpRouteResponse response) => _tcs.TrySetResult(response);
        }

        private sealed class AuthFailureLimiter
        {
            private readonly object _gate = new();
            private readonly Queue<long> _failureTimestamps = new();
            private readonly int _maxAttempts;
            private readonly long _windowTicks;
            private int _inFlightChecks;

            public AuthFailureLimiter(int maxAttempts, TimeSpan window)
            {
                if (!TryConvertWindowToStopwatchTicks(window, out var windowTicks))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(window),
                        window,
                        "Window exceeds supported monotonic timer range."
                    );
                }

                _maxAttempts = maxAttempts;
                _windowTicks = windowTicks;
            }

            public bool TryAcquireSlot()
            {
                lock (_gate)
                {
                    // Sample timestamps inside the lock so queued failure timestamps stay monotonically ordered.
                    var now = Stopwatch.GetTimestamp();
                    PruneExpiredLocked(now);
                    if (_failureTimestamps.Count + _inFlightChecks >= _maxAttempts)
                    {
                        return false;
                    }

                    _inFlightChecks++;
                    return true;
                }
            }

            public void ReleaseSlot(bool failed)
            {
                lock (_gate)
                {
                    var now = Stopwatch.GetTimestamp();
                    if (_inFlightChecks > 0)
                    {
                        _inFlightChecks--;
                    }

                    PruneExpiredLocked(now);
                    if (failed)
                    {
                        _failureTimestamps.Enqueue(now);
                    }
                }
            }

            private void PruneExpiredLocked(long now)
            {
                while (_failureTimestamps.Count > 0 && now - _failureTimestamps.Peek() >= _windowTicks)
                {
                    _failureTimestamps.Dequeue();
                }
            }
        }
    }
}
