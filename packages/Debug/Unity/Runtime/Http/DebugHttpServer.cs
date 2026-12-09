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
using UnityKits.Debug.Signals;
#if !NET5_0_OR_GREATER
using System.Diagnostics;
#endif

namespace UnityKits.Debug.Http
{
    /// <summary>
    /// <see cref="DebugHttpServer"/> インスタンスの設定と構築
    /// </summary>
    public sealed class DebugHttpServerBuilder
    {
        /// <summary>
        /// エフェメラルポートを使う既定のループバックバインドアドレス
        /// </summary>
        public const string DefaultBindAddress = "http://127.0.0.1:0/";

        /// <summary>
        /// 処理待ちでキューに入る HTTP 要求の既定の最大数
        /// </summary>
        public const int DefaultMaxQueuedRequests = 64;

        /// <summary>
        /// 許容される HTTP 要求本文の既定の最大サイズ（バイト単位）
        /// </summary>
        public const int DefaultMaxRequestBodyBytes = 1024 * 1024;

        /// <summary>
        /// <see cref="DebugHttpServer.ProcessPendingRequests"/> 呼び出しごとに処理される HTTP 要求の既定の最大数
        /// </summary>
        public const int DefaultMaxRequestsPerStep = 16;

        /// <summary>
        /// 既定の要求タイムアウト（秒単位）
        /// </summary>
        public const int DefaultRequestTimeoutSeconds = 15;

        private readonly DebugHub? _debugHub;
        private readonly SignalHost? _signalHost;
        private string _bindAddress = DefaultBindAddress;
        private string? _bearerToken;
        private bool _allowNonLoopback;
        private bool _autoDispatch;
        private string? _connectionFilePath;
        private int _maxQueuedRequests = DefaultMaxQueuedRequests;
        private int _maxRequestBodyBytes = DefaultMaxRequestBodyBytes;
        private int _maxRequestsPerStep = DefaultMaxRequestsPerStep;
        private TimeSpan _requestTimeout = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);
        private Func<SignalHost>? _replayHostFactory;
        private SignalReplayOptions? _replayOptions;

        internal DebugHttpServerBuilder(DebugHub? debugHub, SignalHost? signalHost)
        {
            if (debugHub is null && signalHost is null)
            {
                throw new ArgumentException("At least one of debugHub or signalHost must be provided.");
            }

            _debugHub = debugHub;
            _signalHost = signalHost;
        }

        /// <summary>
        /// サーバーのループバック HTTP バインドアドレスの設定
        /// </summary>
        /// <param name="bindAddress">ループバックの <c>http://</c> URI（ポート 0 はエフェメラルポートの選択）</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithBindAddress(string bindAddress)
        {
            if (string.IsNullOrWhiteSpace(bindAddress))
            {
                throw new ArgumentException("BindAddress must not be empty.", nameof(bindAddress));
            }

            _bindAddress = bindAddress;
            return this;
        }

        public DebugHttpServerBuilder WithBearerToken(string? bearerToken)
        {
            if (bearerToken is not null && string.IsNullOrWhiteSpace(bearerToken))
            {
                throw new ArgumentException("BearerToken must not be empty or whitespace.", nameof(bearerToken));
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

        /// <summary>
        /// サーバー開始時に接続メタデータを書き込むファイルパスの設定
        /// </summary>
        /// <param name="path">接続ファイルのパス、またはファイルの書き込みを無効化する <see langword="null"/></param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithConnectionFile(string? path)
        {
            _connectionFilePath = path;
            return this;
        }

        /// <summary>
        /// 保留キューに許容される HTTP 要求の最大数の設定
        /// </summary>
        /// <param name="maxQueuedRequests">キューの最大容量（1 以上が必須）</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithMaxQueuedRequests(int maxQueuedRequests)
        {
            if (maxQueuedRequests < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueuedRequests), "MaxQueuedRequests must be positive.");
            }

            _maxQueuedRequests = maxQueuedRequests;
            return this;
        }

        /// <summary>
        /// 許容される HTTP 要求本文の最大サイズ（バイト単位）の設定
        /// </summary>
        /// <param name="maxRequestBodyBytes">本文の最大サイズ（バイト単位、1 以上が必須）</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithMaxRequestBodyBytes(int maxRequestBodyBytes)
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

        /// <summary>
        /// ステップごとに処理される HTTP 要求の既定の最大数の設定
        /// </summary>
        /// <param name="maxRequestsPerStep">ステップごとの最大要求数（1 以上が必須）</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithMaxRequestsPerStep(int maxRequestsPerStep)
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

        /// <summary>
        /// 要求本文の読み取りと要求の完了に許容される最大期間の設定
        /// </summary>
        /// <param name="timeout">正の要求タイムアウト期間</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithRequestTimeout(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "RequestTimeout must be positive.");
            }

            _requestTimeout = timeout;
            return this;
        }

        /// <summary>
        /// 再生エンドポイントが使うホストファクトリとオプションの設定
        /// </summary>
        /// <param name="hostFactory">再生用に新しい <see cref="SignalHost"/> を生成するファクトリ、または再生を無効化する <see langword="null"/></param>
        /// <param name="replayOptions">任意の再生実行オプション</param>
        /// <returns>現在のビルダーインスタンス</returns>
        public DebugHttpServerBuilder WithReplayHostFactory(
            Func<SignalHost>? hostFactory,
            SignalReplayOptions? replayOptions = null
        )
        {
            _replayHostFactory = hostFactory;
            _replayOptions = replayOptions;
            return this;
        }

        /// <summary>
        /// 設定済みの <see cref="DebugHttpServer"/> インスタンスの構築
        /// </summary>
        /// <returns>新しい <see cref="DebugHttpServer"/></returns>
        public DebugHttpServer Build()
        {
            DebugHttpServer.ValidateBindAddress(_bindAddress, _allowNonLoopback, _bearerToken);
            return new DebugHttpServer(
                _debugHub,
                _signalHost,
                _bindAddress,
                _bearerToken,
                _allowNonLoopback,
                _autoDispatch,
                _connectionFilePath,
                _maxQueuedRequests,
                _maxRequestBodyBytes,
                _maxRequestsPerStep,
                _requestTimeout,
                _replayHostFactory,
                _replayOptions
            );
        }
    }

    /// <summary>
    /// 認証付きローカルループバック HTTP サーバー越しの <see cref="DebugHub"/> および <see cref="SignalHost"/> の公開
    /// </summary>
    public sealed class DebugHttpServer : IDisposable, IAsyncDisposable
    {
        private const int TokenByteCount = 32;
        private const int AutoDispatchPollDelayMs = 5;
        private const int MaxPortRetryCount = 8;
        private const int StreamReadChunkBytes = 4096;
        private const int MaxConcurrentConnections = 64;

        private sealed class ServerResponse
        {
            internal ServerResponse(int statusCode, string body, string? allowHeader = null)
            {
                StatusCode = statusCode;
                Body = body;
                AllowHeader = allowHeader;
            }

            internal int StatusCode { get; }

            internal string Body { get; }

            internal string? AllowHeader { get; }

            internal static ServerResponse Json<T>(int statusCode, T payload) =>
                new ServerResponse(statusCode, JsonSerializer.Serialize(payload, DebugHttpJson.Options));

            internal static ServerResponse Error(int statusCode, string code, string message) =>
                Json(statusCode, new DebugErrorResponseDto { Code = code, Error = message });

            internal static ServerResponse MethodNotAllowed(string allow) =>
                new ServerResponse(
                    405,
                    JsonSerializer.Serialize(
                        new DebugErrorResponseDto
                        {
                            Code = "MethodNotAllowed",
                            Error = "Method not allowed. Allowed: " + allow,
                        },
                        DebugHttpJson.Options
                    ),
                    allow
                );
        }

        private sealed class PendingRequest : IDisposable
        {
            private readonly TaskCompletionSource<ServerResponse> _completion =
                new TaskCompletionSource<ServerResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly object _ctsLock = new object();
            private volatile bool _cancelled;
            private bool _disposed;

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

            internal CancellationToken CancellationToken
            {
                get
                {
                    lock (_ctsLock)
                    {
                        return _disposed ? new CancellationToken(canceled: true) : _cts.Token;
                    }
                }
            }

            internal bool IsCancelled => _cancelled;

            internal void Cancel()
            {
                _cancelled = true;
                lock (_ctsLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _cts.Cancel();
                }
            }

            internal void Complete(ServerResponse response) => _completion.TrySetResult(response);

            public void Dispose()
            {
                lock (_ctsLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _cts.Dispose();
                }
            }
        }

        private readonly DebugHub? _debugHub;
        private readonly SignalHost? _signalHost;
        private readonly string _bindAddress;
        private readonly string? _configuredBearerToken;
        private readonly bool _allowNonLoopback;
        private readonly bool _autoDispatch;
        private readonly string? _connectionFilePath;
        private readonly int _maxQueuedRequests;
        private readonly int _maxRequestBodyBytes;
        private readonly int _maxRequestsPerStep;
        private readonly TimeSpan _requestTimeout;
        private readonly Func<SignalHost>? _replayHostFactory;
        private readonly SignalReplayOptions? _replayOptions;

        private readonly object _dispatchGate = new object();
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
        private DateTimeOffset _startedAtUtc;
        private int _queuedCount;
        private int _deferredCount;
        private bool _started;
        private int _disposed;

        private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        /// <summary>
        /// 指定された <see cref="DebugHub"/> に対する既定の設定での新しい <see cref="DebugHttpServer"/> の初期化
        /// </summary>
        /// <param name="debugHub">公開する <see cref="DebugHub"/></param>
        public DebugHttpServer(DebugHub debugHub)
            : this(
                debugHub ?? throw new ArgumentNullException(nameof(debugHub)),
                null,
                DebugHttpServerBuilder.DefaultBindAddress,
                null,
                false,
                false,
                null,
                DebugHttpServerBuilder.DefaultMaxQueuedRequests,
                DebugHttpServerBuilder.DefaultMaxRequestBodyBytes,
                DebugHttpServerBuilder.DefaultMaxRequestsPerStep,
                TimeSpan.FromSeconds(DebugHttpServerBuilder.DefaultRequestTimeoutSeconds),
                null,
                null
            ) { }

        public DebugHttpServer(SignalHost signalHost)
            : this(
                null,
                signalHost ?? throw new ArgumentNullException(nameof(signalHost)),
                DebugHttpServerBuilder.DefaultBindAddress,
                null,
                false,
                false,
                null,
                DebugHttpServerBuilder.DefaultMaxQueuedRequests,
                DebugHttpServerBuilder.DefaultMaxRequestBodyBytes,
                DebugHttpServerBuilder.DefaultMaxRequestsPerStep,
                TimeSpan.FromSeconds(DebugHttpServerBuilder.DefaultRequestTimeoutSeconds),
                null,
                null
            ) { }

        public DebugHttpServer(DebugHub? debugHub, SignalHost? signalHost)
            : this(
                debugHub,
                signalHost,
                DebugHttpServerBuilder.DefaultBindAddress,
                null,
                false,
                false,
                null,
                DebugHttpServerBuilder.DefaultMaxQueuedRequests,
                DebugHttpServerBuilder.DefaultMaxRequestBodyBytes,
                DebugHttpServerBuilder.DefaultMaxRequestsPerStep,
                TimeSpan.FromSeconds(DebugHttpServerBuilder.DefaultRequestTimeoutSeconds),
                null,
                null
            ) { }

        internal DebugHttpServer(
            DebugHub? debugHub,
            SignalHost? signalHost,
            string bindAddress,
            string? bearerToken,
            bool allowNonLoopback,
            bool autoDispatch,
            string? connectionFilePath,
            int maxQueuedRequests,
            int maxRequestBodyBytes,
            int maxRequestsPerStep,
            TimeSpan requestTimeout,
            Func<SignalHost>? replayHostFactory,
            SignalReplayOptions? replayOptions
        )
        {
            if (debugHub is null && signalHost is null)
            {
                throw new ArgumentException("At least one of debugHub or signalHost must be provided.");
            }

            ValidateBindAddress(bindAddress, allowNonLoopback, bearerToken);
            _debugHub = debugHub;
            _signalHost = signalHost;
            _bindAddress = bindAddress;
            _configuredBearerToken = bearerToken;
            _allowNonLoopback = allowNonLoopback;
            _autoDispatch = autoDispatch;
            _connectionFilePath = connectionFilePath;
            _maxQueuedRequests = maxQueuedRequests;
            _maxRequestBodyBytes = maxRequestBodyBytes;
            _maxRequestsPerStep = maxRequestsPerStep;
            _requestTimeout = requestTimeout;
            _replayHostFactory = replayHostFactory;
            _replayOptions = replayOptions;
        }

        public static DebugHttpServerBuilder Create(DebugHub debugHub) =>
            new DebugHttpServerBuilder(debugHub ?? throw new ArgumentNullException(nameof(debugHub)), null);

        public static DebugHttpServerBuilder Create(SignalHost signalHost) =>
            new DebugHttpServerBuilder(null, signalHost ?? throw new ArgumentNullException(nameof(signalHost)));

        public static DebugHttpServerBuilder Create(DebugHub debugHub, SignalHost signalHost) =>
            new DebugHttpServerBuilder(
                debugHub ?? throw new ArgumentNullException(nameof(debugHub)),
                signalHost ?? throw new ArgumentNullException(nameof(signalHost))
            );

        public DebugHub? Hub => _debugHub;

        public SignalHost? SignalHost => _signalHost;

        public Uri Endpoint =>
            _endpoint ?? throw new InvalidOperationException("The HTTP server has not been started.");

        public Uri BaseUri => Endpoint;

        public int BoundPort => _endpoint?.Port ?? 0;

        public string Token =>
            _started ? _token : throw new InvalidOperationException("The HTTP server has not been started.");

        public string? ConnectionFilePath => _writtenConnectionFile;

        public bool IsStarted => _started && !IsDisposed;

        public bool IsRunning => IsStarted;

        public int Pump(int? maxRequests = null) => ProcessPendingRequests(maxRequests);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }

        /// <summary>
        /// ループバック HTTP 要求のリッスン開始と接続ファイルの書き込み（任意）
        /// </summary>
        /// <returns>現在の <see cref="DebugHttpServer"/> インスタンス</returns>
        public DebugHttpServer Start()
        {
#if NET7_0_OR_GREATER
            ObjectDisposedException.ThrowIf(IsDisposed, this);
#else
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(DebugHttpServer));
            }
#endif

            if (_started)
            {
                throw new InvalidOperationException("The HTTP server has already been started.");
            }

            _token = _configuredBearerToken ?? GenerateToken();
            _tokenBytes = Encoding.UTF8.GetBytes("Bearer " + _token);
            (_listener, _endpoint) = StartListener(_bindAddress, _allowNonLoopback, _configuredBearerToken);
            _startedAtUtc = DateTimeOffset.UtcNow;
            _cancellation = new CancellationTokenSource();
            _started = true;

            try
            {
                if (!string.IsNullOrWhiteSpace(_connectionFilePath))
                {
                    var info = new DebugConnectionInfo
                    {
                        ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
#if NET5_0_OR_GREATER
                        ProcessId = Environment.ProcessId,
#else
                        ProcessId = Process.GetCurrentProcess().Id,
#endif
                        Url = _endpoint.ToString(),
                        Port = _endpoint.Port,
                        Token = _token,
                        StartedAtUtc = _startedAtUtc,
                    };
                    DebugConnectionFile.Write(_connectionFilePath!, info);
                    _writtenConnectionFile = Path.GetFullPath(_connectionFilePath!);
                }

                _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cancellation.Token));
                return this;
            }
            catch
            {
                if (_writtenConnectionFile is not null)
                {
                    DebugConnectionFile.Delete(_writtenConnectionFile, _token);
                    _writtenConnectionFile = null;
                }

                _started = false;
                _endpoint = null;
                _token = string.Empty;
                _tokenBytes = Array.Empty<byte>();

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

        /// <summary>
        /// 設定された上限まで、呼び出しスレッド上でのキュー済みおよび延期済み HTTP 要求の処理
        /// </summary>
        /// <param name="maxCount">処理する要求の任意の最大数（既定は設定されたステップごとの上限）</param>
        /// <returns>この呼び出しで処理された要求の数</returns>
        public int ProcessPendingRequests(int? maxCount = null)
        {
#if NET7_0_OR_GREATER
            ObjectDisposedException.ThrowIf(IsDisposed, this);
#else
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(DebugHttpServer));
            }
#endif

            if (!_started)
            {
                return 0;
            }

            var limit = maxCount ?? _maxRequestsPerStep;
            if (limit < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount), "maxCount must be at least 1.");
            }

            if (Volatile.Read(ref _queuedCount) == 0 && Volatile.Read(ref _deferredCount) == 0)
            {
                return 0;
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
                        Volatile.Write(ref _deferredCount, _deferred.Count);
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
                        Volatile.Write(ref _deferredCount, _deferred.Count);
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
                        if (IsDisposed)
                        {
                            request.Complete(
                                ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down.")
                            );
                            request.Dispose();
                        }
                        else
                        {
                            _deferred.Add(request);
                            Volatile.Write(ref _deferredCount, _deferred.Count);
                        }
                    }
                }

                processed++;
            }

            return processed;
        }

        /// <summary>
        /// HTTP リスナーの停止、保留中要求のキャンセル、接続ファイルの削除とリソースの解放
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            var hadPending = false;
            while (_queue.TryDequeue(out var queued))
            {
                Interlocked.Decrement(ref _queuedCount);
                queued.Cancel();
                queued.Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
                queued.Dispose();
                hadPending = true;
            }

            lock (_deferredLock)
            {
                for (var i = 0; i < _deferred.Count; i++)
                {
                    _deferred[i].Cancel();
                    _deferred[i]
                        .Complete(ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."));
                    _deferred[i].Dispose();
                    hadPending = true;
                }

                _deferred.Clear();
                Volatile.Write(ref _deferredCount, 0);
            }

            if (hadPending)
            {
                Thread.Sleep(25);
            }

            _cancellation?.Cancel();

            if (_listener is not null)
            {
                try
                {
                    _listener.Abort();
                }
                catch (ObjectDisposedException) { }
                catch (HttpListenerException) { }

                _listener = null;
            }

            if (_writtenConnectionFile is not null)
            {
                DebugConnectionFile.Delete(_writtenConnectionFile, _token);
                _writtenConnectionFile = null;
            }

            if (_acceptLoop is not null)
            {
                try
                {
                    _acceptLoop.Wait(TimeSpan.FromMilliseconds(100));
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
            if (path.Length > 1 && path.EndsWith('/'))
            {
                path = path.TrimEnd('/');
            }

            var isGet = string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase);
            var isPost = string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(path, DebugHttpRoutes.Health, StringComparison.Ordinal))
            {
                return isGet ? HandleStatus() : ServerResponse.MethodNotAllowed("GET");
            }

            if (string.Equals(path, DebugHttpRoutes.DebugSnapshot, StringComparison.Ordinal))
            {
                return isGet ? HandleDebugSnapshot(request.Query) : ServerResponse.MethodNotAllowed("GET");
            }

            if (string.Equals(path, DebugHttpRoutes.DebugSections, StringComparison.Ordinal))
            {
                return isGet ? HandleDebugSections() : ServerResponse.MethodNotAllowed("GET");
            }

            if (path.StartsWith(DebugHttpRoutes.DebugSections + "/", StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                var sectionName = UnescapeSubstring(path, DebugHttpRoutes.DebugSections.Length + 1);
                return HandleDebugSection(sectionName);
            }

            if (string.Equals(path, DebugHttpRoutes.DebugControls, StringComparison.Ordinal))
            {
                return isGet ? HandleDebugControls() : ServerResponse.MethodNotAllowed("GET");
            }

            if (
                path.StartsWith(DebugHttpRoutes.DebugControls + "/", StringComparison.Ordinal)
                && path.EndsWith("/invoke", StringComparison.Ordinal)
            )
            {
                var start = DebugHttpRoutes.DebugControls.Length + 1;
                var length = path.Length - start - "/invoke".Length;
                if (length > 0)
                {
                    if (!isPost)
                    {
                        return ServerResponse.MethodNotAllowed("POST");
                    }

                    var controlId = UnescapeSubstring(path, start, length);
                    return HandleDebugControlInvoke(controlId);
                }
            }

            if (
                path.StartsWith(DebugHttpRoutes.DebugControls + "/", StringComparison.Ordinal)
                && path.EndsWith("/value", StringComparison.Ordinal)
            )
            {
                var start = DebugHttpRoutes.DebugControls.Length + 1;
                var length = path.Length - start - "/value".Length;
                if (length > 0)
                {
                    if (!isPost)
                    {
                        return ServerResponse.MethodNotAllowed("POST");
                    }

                    var controlId = UnescapeSubstring(path, start, length);
                    return HandleDebugControlValue(controlId, request.Body);
                }
            }

            if (string.Equals(path, DebugHttpRoutes.SignalNodes, StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleListNodes(request.Query);
            }

            if (path.StartsWith(DebugHttpRoutes.SignalNodes + "/", StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                if (_signalHost is null)
                {
                    return SignalHostNotConfigured();
                }

                var nodeId = UnescapeSubstring(path, DebugHttpRoutes.SignalNodes.Length + 1);
                return HandleGetNode(nodeId);
            }

            if (string.Equals(path, DebugHttpRoutes.SignalSnapshot, StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleSnapshot();
            }

            if (string.Equals(path, DebugHttpRoutes.SignalCommands, StringComparison.Ordinal))
            {
                if (!isPost)
                {
                    return ServerResponse.MethodNotAllowed("POST");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleCommand(request);
            }

            if (
                path.StartsWith(DebugHttpRoutes.SignalCommands + "/", StringComparison.Ordinal)
                && path.EndsWith("/cancel", StringComparison.Ordinal)
            )
            {
                var start = DebugHttpRoutes.SignalCommands.Length + 1;
                var length = path.Length - start - "/cancel".Length;
                if (length > 0)
                {
                    if (!isPost)
                    {
                        return ServerResponse.MethodNotAllowed("POST");
                    }

                    if (_signalHost is null)
                    {
                        return SignalHostNotConfigured();
                    }

                    var commandId = UnescapeSubstring(path, start, length);
                    return HandleCancelCommand(commandId);
                }
            }

            if (path.StartsWith(DebugHttpRoutes.SignalCommands + "/", StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                if (_signalHost is null)
                {
                    return SignalHostNotConfigured();
                }

                var commandId = UnescapeSubstring(path, DebugHttpRoutes.SignalCommands.Length + 1);
                return HandleGetCommand(commandId);
            }

            if (string.Equals(path, DebugHttpRoutes.SignalWait, StringComparison.Ordinal))
            {
                if (!isPost)
                {
                    return ServerResponse.MethodNotAllowed("POST");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleWait(request);
            }

            if (string.Equals(path, DebugHttpRoutes.SignalRecordingStart, StringComparison.Ordinal))
            {
                if (!isPost)
                {
                    return ServerResponse.MethodNotAllowed("POST");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleRecordingStart(request);
            }

            if (string.Equals(path, DebugHttpRoutes.SignalRecordingStop, StringComparison.Ordinal))
            {
                if (!isPost)
                {
                    return ServerResponse.MethodNotAllowed("POST");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleRecordingStop();
            }

            if (string.Equals(path, DebugHttpRoutes.SignalRecordings, StringComparison.Ordinal))
            {
                if (!isGet)
                {
                    return ServerResponse.MethodNotAllowed("GET");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleListRecordings();
            }

            if (string.Equals(path, DebugHttpRoutes.SignalReplay, StringComparison.Ordinal))
            {
                if (!isPost)
                {
                    return ServerResponse.MethodNotAllowed("POST");
                }

                return _signalHost is null ? SignalHostNotConfigured() : HandleReplay(request);
            }

            return ServerResponse.Error(404, "NotFound", "Unknown endpoint: " + method + " " + path);
        }

        private static ServerResponse DebugHubNotConfigured() =>
            ServerResponse.Error(501, "DebugHubNotConfigured", "This server does not have a DebugHub configured.");

        private static ServerResponse SignalHostNotConfigured() =>
            ServerResponse.Error(501, "SignalHostNotConfigured", "This server does not have a SignalHost configured.");

        private ServerResponse HandleStatus() =>
            ServerResponse.Json(
                200,
                new DebugStatusDto
                {
                    ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
                    HasDebugHub = _debugHub is not null,
                    SectionCount = _debugHub?.Sections.Count ?? 0,
                    ControlCount = _debugHub?.Controls.Count ?? 0,
                    HasSignalHost = _signalHost is not null,
                    Revision = _signalHost?.Revision ?? 0,
                    NodeCount = _signalHost?.NodeCount ?? 0,
                    PendingCommandCount = _signalHost?.PendingCommandCount ?? 0,
                    IsRecording = _signalHost?.IsRecording ?? false,
                    CurrentRecordingId = _signalHost?.CurrentRecordingId,
                    LastRecordingId = _signalHost?.LastRecordingId,
                    StartedAtUtc = _startedAtUtc,
                }
            );

        private ServerResponse HandleDebugSnapshot(string query)
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            if (string.IsNullOrEmpty(query))
            {
                var snapshot = _debugHub.CaptureSnapshot();
                return new ServerResponse(200, snapshot.ToJson());
            }

            string? sectionName = null;
            var trimmed = query.StartsWith('?') ? query.Substring(1) : query;
            foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                var key = eq >= 0 ? UnescapeSubstring(pair, 0, eq) : Uri.UnescapeDataString(pair);
                var val = eq >= 0 ? UnescapeSubstring(pair, eq + 1) : string.Empty;
                if (!string.Equals(key, "section", StringComparison.Ordinal))
                {
                    continue;
                }

                if (sectionName is not null || string.IsNullOrWhiteSpace(val))
                {
                    return ServerResponse.Error(
                        400,
                        "InvalidQuery",
                        "Query parameter 'section' must be a single non-empty value."
                    );
                }

                sectionName = val;
            }

            if (sectionName is null)
            {
                var snapshot = _debugHub.CaptureSnapshot();
                return new ServerResponse(200, snapshot.ToJson());
            }

            return HandleDebugSection(sectionName);
        }

        private ServerResponse HandleDebugSections()
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            var names = new List<string>();
            foreach (var section in _debugHub.Sections.Sections)
            {
                names.Add(section.Name);
            }

            names.Sort(StringComparer.Ordinal);
            return ServerResponse.Json(200, new DebugSectionsResponseDto { Sections = names });
        }

        private ServerResponse HandleDebugSection(string sectionName)
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                return ServerResponse.Error(404, "SectionNotFound", "Section name must not be empty.");
            }

            var snapshot = _debugHub.CaptureSection(sectionName);
            if (snapshot is null)
            {
                return ServerResponse.Error(404, "SectionNotFound", "Section '" + sectionName + "' was not found.");
            }

            return ServerResponse.Json(200, snapshot);
        }

        private ServerResponse HandleDebugControls()
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            var controls = new List<DebugControlSnapshot>(_debugHub.Controls.CaptureSnapshots());
            return ServerResponse.Json(200, new DebugControlsResponseDto { Controls = controls });
        }

        private ServerResponse HandleDebugControlInvoke(string controlId)
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            var result = _debugHub.Invoke(controlId);
            return CreateDebugControlResponse(result);
        }

        private ServerResponse HandleDebugControlValue(string controlId, string body)
        {
            if (_debugHub is null)
            {
                return DebugHubNotConfigured();
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return ServerResponse.Error(
                    400,
                    "InvalidBody",
                    "Request body must be a JSON object with a 'value' property."
                );
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                if (
                    document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("value", out var valueElement)
                )
                {
                    return ServerResponse.Error(
                        400,
                        "InvalidBody",
                        "Request body must be a JSON object with a 'value' property."
                    );
                }

                var result = _debugHub.SetValue(controlId, valueElement.Clone());
                return CreateDebugControlResponse(result);
            }
            catch (JsonException exception)
            {
                return ServerResponse.Error(400, "InvalidJson", exception.Message);
            }
        }

        private static ServerResponse CreateDebugControlResponse(DebugControlResult result)
        {
            var statusCode = result.Error switch
            {
                DebugControlError.None => 200,
                DebugControlError.NotFound => 404,
                DebugControlError.NotInteractable => 409,
                DebugControlError.OperationNotSupported => 400,
                DebugControlError.InvalidValue => 400,
                _ => 500,
            };

            return ServerResponse.Json(
                statusCode,
                new
                {
                    isSuccess = result.IsSuccess,
                    error = result.Error,
                    errorMessage = result.ErrorMessage,
                }
            );
        }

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
                    var key = eq >= 0 ? UnescapeSubstring(pair, 0, eq) : Uri.UnescapeDataString(pair);
                    var val = eq >= 0 ? UnescapeSubstring(pair, eq + 1) : string.Empty;

                    if (
                        string.Equals(key, "kind", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(val)
                    )
                    {
#if NET5_0_OR_GREATER
                        if (
                            !Enum.TryParse<SignalNodeKind>(val, ignoreCase: true, out var parsedKind)
                            || !Enum.IsDefined(parsedKind)
                        )
#else
                        if (
                            !Enum.TryParse<SignalNodeKind>(val, ignoreCase: true, out var parsedKind)
                            || !Enum.IsDefined(typeof(SignalNodeKind), parsedKind)
                        )
#endif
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

            var nodes = _signalHost!.GetNodes(kindFilter, prefixFilter, enabledOnly);
            var dto = new SignalNodesResponseDto();
            for (var i = 0; i < nodes.Count; i++)
            {
                dto.Nodes.Add(ToNodeDto(nodes[i]));
            }

            return ServerResponse.Json(200, dto);
        }

        private ServerResponse HandleGetNode(string nodeId)
        {
            if (!_signalHost!.TryGetNode(nodeId, out var node) || node is null)
            {
                return ServerResponse.Error(404, "NodeNotFound", "Node not found: " + nodeId);
            }

            return ServerResponse.Json(200, ToNodeDto(node));
        }

        private ServerResponse HandleSnapshot()
        {
            var snapshot = _signalHost!.CaptureSnapshot();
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
            if (!_signalHost!.TryGetCommand(commandId, out var result) || result is null)
            {
                return ServerResponse.Error(404, "CommandNotFound", "Command not found: " + commandId);
            }

            return ServerResponse.Json(200, ToCommandDto(result));
        }

        private ServerResponse HandleCancelCommand(string commandId)
        {
            var cancelled = _signalHost!.CancelCommand(commandId);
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
                dto = JsonSerializer.Deserialize<SignalCommandRequestDto>(request.Body, DebugHttpJson.Options);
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

            var handle = _signalHost!.Enqueue(command);
            if (!dto.WaitForCompletion)
            {
                if (handle.Completion.IsCompleted)
                {
                    var result = handle.Completion.GetAwaiter().GetResult();
                    return ServerResponse.Json(GetCommandStatusCode(result), ToCommandDto(result));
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
                var result = handle.Completion.GetAwaiter().GetResult();
                return ServerResponse.Json(GetCommandStatusCode(result), ToCommandDto(result));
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

        private static int GetCommandStatusCode(SignalCommandResult result) =>
            result.Status == SignalStatus.Rejected
            && string.Equals(result.ErrorCode, "QueueFull", StringComparison.Ordinal)
                ? 503
                : 200;

        private ServerResponse? HandleWait(PendingRequest request)
        {
            SignalWaitRequestDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<SignalWaitRequestDto>(request.Body, DebugHttpJson.Options);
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
            var waitTask = _signalHost!.WaitForNodeAsync(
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
            _signalHost!.TryGetNode(nodeId, out var node);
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
                        DebugHttpJson.Options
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
                var id = _signalHost!.StartRecording(recordingId);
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
                var recording = _signalHost!.StopRecording();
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
            var store = _signalHost!.RecordingStore;
            var ids = store is null ? Array.Empty<string>() : store.ListIds();
            return ServerResponse.Json(200, new SignalRecordingsResponseDto { Recordings = new List<string>(ids) });
        }

        private ServerResponse? HandleReplay(PendingRequest request)
        {
            var store = _signalHost!.RecordingStore;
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
                    var dto = JsonSerializer.Deserialize<SignalReplayRequestDto>(request.Body, DebugHttpJson.Options);
                    recordingId = dto?.RecordingId;
                }
                catch (JsonException exception)
                {
                    return ServerResponse.Error(400, "InvalidJson", exception.Message);
                }
            }

            var targetId = string.IsNullOrWhiteSpace(recordingId) ? _signalHost!.LastRecordingId : recordingId;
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
                            ServerResponse.Error(403, "OriginRejected", "Cross-origin requests are not allowed."),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (!IsHostAllowed(context.Request.Headers["Host"]))
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(
                                403,
                                "InvalidHost",
                                "The Host header does not match the bound address."
                            ),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (!IsAuthorized(context.Request.Headers["Authorization"]))
                {
                    context.Response.Headers["WWW-Authenticate"] = "Bearer";
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(401, "Unauthorized", "Missing or invalid Bearer token."),
                            cancellationToken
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
                            ServerResponse.Error(408, "RequestTimeout", "Timed out reading the request body."),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (!bodyOk)
                {
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(413, "PayloadTooLarge", "Request body exceeds the configured limit."),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                if (_autoDispatch)
                {
                    using var autoPending = new PendingRequest(
                        context.Request.HttpMethod,
                        context.Request.Url?.AbsolutePath ?? "/",
                        context.Request.Url?.Query ?? string.Empty,
                        body
                    );
                    ServerResponse? immediate;
                    lock (_dispatchGate)
                    {
                        immediate = ExecuteWithErrorHandling(() => HandleRequest(autoPending));
                    }

                    while (immediate is null && !timeoutCts.IsCancellationRequested)
                    {
                        if (autoPending.DeferredCheck is null)
                        {
                            break;
                        }

                        try
                        {
                            await Task.Delay(AutoDispatchPollDelayMs, timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }

                        lock (_dispatchGate)
                        {
                            immediate = ExecuteWithErrorHandling(() => autoPending.DeferredCheck?.Invoke());
                        }
                    }

                    if (immediate is null)
                    {
                        autoPending.Cancel();
                        immediate = cancellationToken.IsCancellationRequested
                            ? ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down.")
                            : ServerResponse.Error(
                                504,
                                "RequestTimeout",
                                "Timed out waiting for the host to process the request."
                            );
                    }

                    using var autoWriteCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    autoWriteCts.CancelAfter(_requestTimeout);
                    await WriteResponseAsync(context.Response, immediate, autoWriteCts.Token).ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                var count = Interlocked.Increment(ref _queuedCount);
                if (count > _maxQueuedRequests)
                {
                    Interlocked.Decrement(ref _queuedCount);
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(503, "QueueFull", "The server request queue is full."),
                            cancellationToken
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
                if (IsDisposed)
                {
                    pending.Cancel();
                    pending.Dispose();
                    using var shutdownWriteCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    shutdownWriteCts.CancelAfter(_requestTimeout);
                    await WriteResponseAsync(
                            context.Response,
                            ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down."),
                            shutdownWriteCts.Token
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                    return;
                }

                var delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                var completed = await Task.WhenAny(pending.Completion, delayTask).ConfigureAwait(false);
                if (completed == pending.Completion)
                {
                    timeoutCts.Cancel();
                    using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    writeCts.CancelAfter(_requestTimeout);
                    await WriteResponseAsync(
                            context.Response,
                            await pending.Completion.ConfigureAwait(false),
                            writeCts.Token
                        )
                        .ConfigureAwait(false);
                    responseCompleted = true;
                }
                else
                {
                    pending.Cancel();
                    var errorResponse = cancellationToken.IsCancellationRequested
                        ? ServerResponse.Error(503, "ServerShuttingDown", "The HTTP server is shutting down.")
                        : ServerResponse.Error(
                            504,
                            "RequestTimeout",
                            "Timed out waiting for the host to process the request."
                        );
                    using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    writeCts.CancelAfter(_requestTimeout);
                    await WriteResponseAsync(context.Response, errorResponse, writeCts.Token).ConfigureAwait(false);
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
            return CryptographicOperations.FixedTimeEquals(actual, _tokenBytes);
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

        private static ServerResponse? ExecuteWithErrorHandling(Func<ServerResponse?> action)
        {
            try
            {
                return action();
            }
            catch (Exception exception)
                when (exception is FormatException || exception is ArgumentException || exception is JsonException)
            {
                return ServerResponse.Error(400, "InvalidRequest", exception.Message);
            }
            catch (Exception exception)
            {
                return ServerResponse.Error(500, "InternalError", exception.Message);
            }
        }

        private static async Task WriteResponseAsync(
            HttpListenerResponse response,
            ServerResponse serverResponse,
            CancellationToken cancellationToken
        )
        {
            var bytes = Encoding.UTF8.GetBytes(serverResponse.Body);
            response.StatusCode = serverResponse.StatusCode;
            if (!string.IsNullOrEmpty(serverResponse.AllowHeader))
            {
                response.Headers["Allow"] = serverResponse.AllowHeader;
            }

            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
            response.OutputStream.Close();
        }

        internal static Uri ValidateLoopbackBindAddress(string bindAddress) =>
            ValidateBindAddress(bindAddress, allowNonLoopback: false, bearerToken: null);

        internal static Uri ValidateBindAddress(string bindAddress, bool allowNonLoopback, string? bearerToken)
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
                if (!allowNonLoopback)
                {
                    throw new ArgumentException("BindAddress must be a loopback address.", nameof(bindAddress));
                }

                if (string.IsNullOrWhiteSpace(bearerToken))
                {
                    throw new ArgumentException(
                        "An explicit BearerToken is required when binding to a non-loopback address.",
                        nameof(bearerToken)
                    );
                }
            }

            return parsed;
        }

        private bool IsHostAllowed(string? hostHeader)
        {
            if (string.IsNullOrWhiteSpace(hostHeader) || _endpoint is null)
            {
                return false;
            }

            var hostOnly = ExtractHostName(hostHeader.Trim());
            if (string.IsNullOrEmpty(hostOnly))
            {
                return false;
            }

            var boundHost = _endpoint.Host;
            if (string.Equals(boundHost, hostOnly, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (_endpoint.IsLoopback && IsLoopbackHostName(hostOnly))
            {
                return true;
            }

            return false;
        }

        private static string ExtractHostName(string hostHeader)
        {
            if (hostHeader.StartsWith('['))
            {
                var closeIdx = hostHeader.IndexOf(']');
                return closeIdx > 1 ? hostHeader.Substring(1, closeIdx - 1) : string.Empty;
            }

            var colonIdx = hostHeader.IndexOf(':');
            return colonIdx >= 0 ? hostHeader.Substring(0, colonIdx) : hostHeader;
        }

        private static bool IsLoopbackHostName(string host) =>
            string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(host, "::1", StringComparison.Ordinal);

        private static (HttpListener Listener, Uri Endpoint) StartListener(
            string bindAddress,
            bool allowNonLoopback,
            string? bearerToken
        )
        {
            var parsed = ValidateBindAddress(bindAddress, allowNonLoopback, bearerToken);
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
                var port = AllocateLoopbackPort(parsed);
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

        private static int AllocateLoopbackPort(Uri bindUri)
        {
            var address = bindUri.HostNameType == UriHostNameType.IPv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback;
            var probe = new TcpListener(address, 0);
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

        private static string UnescapeSubstring(string value, int startIndex) =>
#if NET9_0_OR_GREATER
            Uri.UnescapeDataString(value.AsSpan(startIndex));
#else
            Uri.UnescapeDataString(value.Substring(startIndex));
#endif

        private static string UnescapeSubstring(string value, int startIndex, int length) =>
#if NET9_0_OR_GREATER
            Uri.UnescapeDataString(value.AsSpan(startIndex, length));
#else
            Uri.UnescapeDataString(value.Substring(startIndex, length));
#endif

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
