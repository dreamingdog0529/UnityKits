using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnitySignalHostBuilder
    {
        public const int DefaultMaxCommandsPerFrame = 64;
        public const int DefaultMaxHttpRequestsPerFrame = 16;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _enableHttpServer;
        private Action<SignalHttpServerBuilder>? _configureHttpServer;
        private int _maxCommandsPerFrame = DefaultMaxCommandsPerFrame;
        private int _maxHttpRequestsPerFrame = DefaultMaxHttpRequestsPerFrame;

        internal UnitySignalHostBuilder() { }

        public UnitySignalHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        public UnitySignalHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        public UnitySignalHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        public UnitySignalHostBuilder WithHttpServer(Action<SignalHttpServerBuilder>? configure = null)
        {
            _enableHttpServer = true;
            _configureHttpServer = configure;
            return this;
        }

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

    public sealed class UnitySignalHost : IDisposable
    {
        private readonly bool _enableHttpServer;
        private readonly Action<SignalHttpServerBuilder>? _configureHttpServer;
        private readonly int _maxCommandsPerFrame;
        private readonly int _maxHttpRequestsPerFrame;
        private SignalHttpServer? _httpServer;
        private bool _started;
        private bool _disposed;

        public UnitySignalHost()
            : this(
                TimeProvider.System,
                null,
                null,
                false,
                null,
                UnitySignalHostBuilder.DefaultMaxCommandsPerFrame,
                UnitySignalHostBuilder.DefaultMaxHttpRequestsPerFrame
            ) { }

        internal UnitySignalHost(
            TimeProvider timeProvider,
            ILoggerFactory? loggerFactory,
            ISignalRecordingStore? recordingStore,
            bool enableHttpServer,
            Action<SignalHttpServerBuilder>? configureHttpServer,
            int maxCommandsPerFrame,
            int maxHttpRequestsPerFrame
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

        public static UnitySignalHostBuilder Create() => new UnitySignalHostBuilder();

        public SignalHost Host { get; }

        public SignalHttpServer? HttpServer => _httpServer;

        public bool IsStarted => _started && !_disposed;

        public static bool IsDevelopmentAllowed() => Application.isEditor || UnityEngine.Debug.isDebugBuild;

        public UnitySignalHost Start()
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("The Unity signal host has already been started.");
            }

            _started = true;
            if (_enableHttpServer && IsDevelopmentAllowed())
            {
                var serverBuilder = SignalHttpServer.Create(Host);
                _configureHttpServer?.Invoke(serverBuilder);
                _httpServer = serverBuilder.Build().Start();
            }

            return this;
        }

        public int ProcessFrame()
        {
            if (_disposed || !_started)
            {
                return 0;
            }

            var processed = 0;
            if (_httpServer is not null)
            {
                processed += _httpServer.ProcessPendingRequests(_maxHttpRequestsPerFrame);
            }

            processed += Host.ProcessPending(_maxCommandsPerFrame);

            if (_httpServer is not null)
            {
                processed += _httpServer.ProcessPendingRequests(_maxHttpRequestsPerFrame);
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
