using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.Unity
{
    /// <summary>
    /// Configures and builds a <see cref="UnitySignalHost"/> instance.
    /// </summary>
    public sealed class UnitySignalHostBuilder
    {
        /// <summary>
        /// The default maximum number of queued signal commands processed per frame.
        /// </summary>
        public const int DefaultMaxCommandsPerFrame = 64;

        /// <summary>
        /// The default maximum number of HTTP requests processed per frame.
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
        /// Sets the <see cref="TimeProvider"/> used by the underlying <see cref="SignalHost"/>.
        /// </summary>
        /// <param name="timeProvider">The time provider to use.</param>
        /// <returns>The current builder instance.</returns>
        public UnitySignalHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        /// <summary>
        /// Sets the <see cref="ILoggerFactory"/> used by the underlying <see cref="SignalHost"/>.
        /// </summary>
        /// <param name="loggerFactory">The logger factory to use, or <see langword="null"/> to disable logging.</param>
        /// <returns>The current builder instance.</returns>
        public UnitySignalHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        /// <summary>
        /// Sets the <see cref="ISignalRecordingStore"/> used to persist signal recordings.
        /// </summary>
        /// <param name="recordingStore">The recording store to use, or <see langword="null"/> for none.</param>
        /// <returns>The current builder instance.</returns>
        public UnitySignalHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        /// <summary>
        /// Enables the embedded HTTP server when running in a development-allowed Unity environment.
        /// </summary>
        /// <param name="configure">An optional delegate to configure the <see cref="SignalHttpServerBuilder"/>.</param>
        /// <returns>The current builder instance.</returns>
        public UnitySignalHostBuilder WithHttpServer(Action<SignalHttpServerBuilder>? configure = null)
        {
            _enableHttpServer = true;
            _configureHttpServer = configure;
            return this;
        }

        /// <summary>
        /// Sets the maximum number of queued signal commands processed in a single <see cref="UnitySignalHost.ProcessFrame"/> call.
        /// </summary>
        /// <param name="maxCommandsPerFrame">The maximum number of commands per frame (must be at least 1).</param>
        /// <returns>The current builder instance.</returns>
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
        /// Sets the maximum number of HTTP requests processed in a single <see cref="UnitySignalHost.ProcessFrame"/> call.
        /// </summary>
        /// <param name="maxHttpRequestsPerFrame">The maximum number of HTTP requests per frame (must be at least 1).</param>
        /// <returns>The current builder instance.</returns>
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
        /// Builds a configured <see cref="UnitySignalHost"/> instance.
        /// </summary>
        /// <returns>A new <see cref="UnitySignalHost"/>.</returns>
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
    /// Hosts a <see cref="SignalHost"/> and optional <see cref="SignalHttpServer"/> for frame-by-frame Unity execution.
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
        /// Initializes a new <see cref="UnitySignalHost"/> with default settings.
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
        /// Creates a new <see cref="UnitySignalHostBuilder"/> for configuring a <see cref="UnitySignalHost"/>.
        /// </summary>
        /// <returns>A new <see cref="UnitySignalHostBuilder"/>.</returns>
        public static UnitySignalHostBuilder Create() => new UnitySignalHostBuilder();

        /// <summary>
        /// Gets the underlying <see cref="SignalHost"/>.
        /// </summary>
        public SignalHost Host { get; }

        /// <summary>
        /// Gets the active <see cref="SignalHttpServer"/> if started and enabled; otherwise, <see langword="null"/>.
        /// </summary>
        public SignalHttpServer? HttpServer => _httpServer;

        /// <summary>
        /// Gets a value indicating whether the host has been started and not yet disposed.
        /// </summary>
        public bool IsStarted => _started && !_disposed;

        /// <summary>
        /// Returns whether development-only features such as the HTTP server are permitted in the current Unity runtime.
        /// </summary>
        /// <returns><see langword="true"/> in the Unity Editor or a debug build when <see cref="System.Net.HttpListener"/> is supported; otherwise, <see langword="false"/>.</returns>
        public static bool IsDevelopmentAllowed() =>
            (Application.isEditor || UnityEngine.Debug.isDebugBuild) && System.Net.HttpListener.IsSupported;

        /// <summary>
        /// Starts the Unity signal host and its optional HTTP server.
        /// </summary>
        /// <returns>The current <see cref="UnitySignalHost"/> instance.</returns>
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
        /// Processes pending HTTP requests and queued signal commands within the configured per-frame budgets.
        /// </summary>
        /// <returns>The total number of HTTP requests and signal commands processed.</returns>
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
        /// Stops the HTTP server if running and disposes the underlying <see cref="SignalHost"/>.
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
