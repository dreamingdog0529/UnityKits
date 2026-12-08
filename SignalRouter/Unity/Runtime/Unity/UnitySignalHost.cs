using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.Unity
{
    /// <summary>
    /// <see cref="UnitySignalHost"/> インスタンスを構成し構築する。
    /// </summary>
    public sealed class UnitySignalHostBuilder
    {
        /// <summary>
        /// 1フレームで処理されるキュー内シグナルコマンド数の既定の最大値。
        /// </summary>
        public const int DefaultMaxCommandsPerFrame = 64;

        /// <summary>
        /// 1フレームで処理される HTTP リクエスト数の既定の最大値。
        /// </summary>
        public const int DefaultMaxHttpRequestsPerFrame = 16;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _enableHttpServer;
        private Action<SignalHttpServerBuilder>? _configureHttpServer;
        private int _maxCommandsPerFrame = DefaultMaxCommandsPerFrame;
        private int? _maxHttpRequestsPerFrame;

        internal UnitySignalHostBuilder() { }

        /// <summary>
        /// 基になる <see cref="SignalHost"/> が使う <see cref="TimeProvider"/> を設定する。
        /// </summary>
        /// <param name="timeProvider">使う時刻プロバイダー。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        /// <summary>
        /// 基になる <see cref="SignalHost"/> が使う <see cref="ILoggerFactory"/> を設定する。
        /// </summary>
        /// <param name="loggerFactory">使うロガーファクトリ。ログを無効にする場合は <see langword="null"/>。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        /// <summary>
        /// シグナル記録の永続化に使う <see cref="ISignalRecordingStore"/> を設定する。
        /// </summary>
        /// <param name="recordingStore">使う記録ストア。使わない場合は <see langword="null"/>。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        /// <summary>
        /// 開発が許可された Unity 環境で実行するときに、組み込み HTTP サーバーを有効にする。
        /// </summary>
        /// <param name="configure"><see cref="SignalHttpServerBuilder"/> を構成するための任意のデリゲート。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithHttpServer(Action<SignalHttpServerBuilder>? configure = null)
        {
            _enableHttpServer = true;
            _configureHttpServer = configure;
            return this;
        }

        /// <summary>
        /// 1回の <see cref="UnitySignalHost.ProcessFrame"/> 呼び出しで処理されるキュー内シグナルコマンドの最大数を設定する。
        /// </summary>
        /// <param name="maxCommandsPerFrame">1フレームあたりのコマンドの最大数。1以上である必要がある。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithMaxCommandsPerFrame(int maxCommandsPerFrame)
        {
            if (maxCommandsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCommandsPerFrame),
                    "MaxCommandsPerFrame must be at least 1."
                );
            }

            _maxCommandsPerFrame = maxCommandsPerFrame;
            return this;
        }

        /// <summary>
        /// 1回の <see cref="UnitySignalHost.ProcessFrame"/> 呼び出しで処理される HTTP リクエストの最大数を設定する。
        /// </summary>
        /// <param name="maxHttpRequestsPerFrame">1フレームあたりの HTTP リクエストの最大数。1以上である必要がある。</param>
        /// <returns>現在のビルダーインスタンス。</returns>
        public UnitySignalHostBuilder WithMaxHttpRequestsPerFrame(int maxHttpRequestsPerFrame)
        {
            if (maxHttpRequestsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxHttpRequestsPerFrame),
                    "MaxHttpRequestsPerFrame must be at least 1."
                );
            }

            _maxHttpRequestsPerFrame = maxHttpRequestsPerFrame;
            return this;
        }

        /// <summary>
        /// 構成された <see cref="UnitySignalHost"/> インスタンスを構築する。
        /// </summary>
        /// <returns>新しい <see cref="UnitySignalHost"/>。</returns>
        public UnitySignalHost Build() =>
            new UnitySignalHost(
                _timeProvider,
                _loggerFactory,
                _recordingStore,
                _enableHttpServer,
                _configureHttpServer,
                _maxCommandsPerFrame,
                _maxHttpRequestsPerFrame
            );
    }

    /// <summary>
    /// フレーム単位の Unity 実行のために <see cref="SignalHost"/> と任意の <see cref="SignalHttpServer"/> をホストする。
    /// </summary>
    public sealed class UnitySignalHost : IDisposable
    {
        private readonly bool _enableHttpServer;
        private readonly Action<SignalHttpServerBuilder>? _configureHttpServer;
        private readonly int _maxCommandsPerFrame;
        private readonly int? _maxHttpRequestsPerFrame;
        private SignalHttpServer? _httpServer;
        private bool _started;
        private bool _disposed;

        /// <summary>
        /// 既定の設定で <see cref="UnitySignalHost"/> の新しいインスタンスを初期化する。
        /// </summary>
        public UnitySignalHost()
            : this(
                TimeProvider.System,
                null,
                null,
                false,
                null,
                UnitySignalHostBuilder.DefaultMaxCommandsPerFrame,
                null
            ) { }

        internal UnitySignalHost(
            TimeProvider timeProvider,
            ILoggerFactory? loggerFactory,
            ISignalRecordingStore? recordingStore,
            bool enableHttpServer,
            Action<SignalHttpServerBuilder>? configureHttpServer,
            int maxCommandsPerFrame,
            int? maxHttpRequestsPerFrame
        )
        {
            _enableHttpServer = enableHttpServer;
            _configureHttpServer = configureHttpServer;
            _maxCommandsPerFrame = maxCommandsPerFrame;
            _maxHttpRequestsPerFrame = maxHttpRequestsPerFrame;

            Host = SignalHost
                .Create()
                .WithTimeProvider(timeProvider)
                .WithLoggerFactory(loggerFactory)
                .WithRecordingStore(recordingStore)
                .WithImmediateExecution(false)
                .Build();
        }

        /// <summary>
        /// <see cref="UnitySignalHost"/> を構成するための新しい <see cref="UnitySignalHostBuilder"/> を作成する。
        /// </summary>
        /// <returns>新しい <see cref="UnitySignalHostBuilder"/>。</returns>
        public static UnitySignalHostBuilder Create() => new UnitySignalHostBuilder();

        /// <summary>
        /// 基になる <see cref="SignalHost"/> を取得する。
        /// </summary>
        public SignalHost Host { get; }

        /// <summary>
        /// 開始され有効な場合はアクティブな <see cref="SignalHttpServer"/> を取得する。それ以外の場合は <see langword="null"/>。
        /// </summary>
        public SignalHttpServer? HttpServer => _httpServer;

        /// <summary>
        /// ホストが開始され、まだ破棄されていないかどうかを示す値を取得する。
        /// </summary>
        public bool IsStarted => _started && !_disposed;

        /// <summary>
        /// 現在の Unity ランタイムで HTTP サーバーなどの開発専用機能が許可されているかどうかを返す。
        /// </summary>
        /// <returns>Unity エディターまたはデバッグビルドかつ <see cref="System.Net.HttpListener"/> がサポートされている場合は <see langword="true"/>。それ以外の場合は <see langword="false"/>。</returns>
        public static bool IsDevelopmentAllowed() =>
            (Application.isEditor || UnityEngine.Debug.isDebugBuild) && System.Net.HttpListener.IsSupported;

        /// <summary>
        /// Unity シグナルホストと任意の HTTP サーバーを開始する。
        /// </summary>
        /// <returns>現在の <see cref="UnitySignalHost"/> インスタンス。</returns>
        public UnitySignalHost Start()
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("The Unity signal host has already been started.");
            }

            SignalHttpServer? server = null;
            try
            {
                if (_enableHttpServer && IsDevelopmentAllowed())
                {
                    var serverBuilder = SignalHttpServer.Create(Host);
                    _configureHttpServer?.Invoke(serverBuilder);
                    server = serverBuilder.Build();
                    server.Start();
                    _httpServer = server;
                    server = null;
                }

                _started = true;
            }
            catch
            {
                server?.Dispose();
                if (_httpServer is not null)
                {
                    _httpServer.Dispose();
                    _httpServer = null;
                }

                throw;
            }

            return this;
        }

        /// <summary>
        /// 構成されたフレームあたりの予算内で、保留中の HTTP リクエストとキュー内シグナルコマンドを処理する。
        /// </summary>
        /// <returns>処理された HTTP リクエストとシグナルコマンドの合計数。</returns>
        public int ProcessFrame()
        {
            if (_disposed || !_started)
            {
                return 0;
            }

            var httpProcessed = 0;
            var processed = 0;
            if (_httpServer is not null)
            {
                httpProcessed = _httpServer.ProcessPendingRequests(_maxHttpRequestsPerFrame);
                processed += httpProcessed;
            }

            processed += Host.ProcessPending(_maxCommandsPerFrame);

            if (_httpServer is not null)
            {
                if (_maxHttpRequestsPerFrame.HasValue)
                {
                    var remainingHttpBudget = _maxHttpRequestsPerFrame.Value - httpProcessed;
                    if (remainingHttpBudget > 0)
                    {
                        processed += _httpServer.ProcessPendingRequests(remainingHttpBudget);
                    }
                }
                else
                {
                    processed += _httpServer.ProcessPendingRequests();
                }
            }

            return processed;
        }

        /// <summary>
        /// 実行中であれば HTTP サーバーを停止し、基になる <see cref="SignalHost"/> を破棄する。
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _started = false;

            if (_httpServer is not null)
            {
                _httpServer.Dispose();
                _httpServer = null;
            }

            Host.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(UnitySignalHost));
            }
        }
    }
}
