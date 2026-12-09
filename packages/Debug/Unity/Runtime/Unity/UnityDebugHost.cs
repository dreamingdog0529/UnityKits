using System;
using System.Threading;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Unity
{
    public sealed class UnityDebugHostBuilder
    {
        public const int DefaultMaxCommandsPerFrame = 64;
        public const int DefaultMaxHttpRequestsPerFrame = 16;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _enableHttpServer;
        private Action<DebugHttpServerBuilder>? _configureHttpServer;
        private int _maxCommandsPerFrame = DefaultMaxCommandsPerFrame;
        private int? _maxHttpRequestsPerFrame;

        internal UnityDebugHostBuilder() { }

        public UnityDebugHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        public UnityDebugHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        public UnityDebugHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        public UnityDebugHostBuilder WithHttpServer(Action<DebugHttpServerBuilder>? configure = null)
        {
            _enableHttpServer = true;
            _configureHttpServer = configure;
            return this;
        }

        public UnityDebugHostBuilder WithMaxCommandsPerFrame(int maxCommandsPerFrame)
        {
            if (maxCommandsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCommandsPerFrame),
                    maxCommandsPerFrame,
                    "Must be at least 1."
                );
            }

            _maxCommandsPerFrame = maxCommandsPerFrame;
            return this;
        }

        public UnityDebugHostBuilder WithMaxHttpRequestsPerFrame(int maxHttpRequestsPerFrame)
        {
            if (maxHttpRequestsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxHttpRequestsPerFrame),
                    maxHttpRequestsPerFrame,
                    "Must be at least 1."
                );
            }

            _maxHttpRequestsPerFrame = maxHttpRequestsPerFrame;
            return this;
        }

        public UnityDebugHost Build() =>
            new(
                _timeProvider,
                _loggerFactory,
                _recordingStore,
                _enableHttpServer,
                _configureHttpServer,
                _maxCommandsPerFrame,
                _maxHttpRequestsPerFrame
            );
    }

    public sealed class UnityDebugHost : IDisposable
    {
        private readonly bool _enableHttpServer;
        private readonly Action<DebugHttpServerBuilder>? _configureHttpServer;
        private readonly int _maxCommandsPerFrame;
        private readonly int? _maxHttpRequestsPerFrame;
        private DebugHttpServer? _httpServer;
        private bool _started;
        private int _disposed;

        public UnityDebugHost()
            : this(TimeProvider.System, null, null, false, null, UnityDebugHostBuilder.DefaultMaxCommandsPerFrame, null)
        { }

        internal UnityDebugHost(
            TimeProvider timeProvider,
            ILoggerFactory? loggerFactory,
            ISignalRecordingStore? recordingStore,
            bool enableHttpServer,
            Action<DebugHttpServerBuilder>? configureHttpServer,
            int maxCommandsPerFrame,
            int? maxHttpRequestsPerFrame
        )
        {
            _enableHttpServer = enableHttpServer;
            _configureHttpServer = configureHttpServer;
            _maxCommandsPerFrame = maxCommandsPerFrame;
            _maxHttpRequestsPerFrame = maxHttpRequestsPerFrame;

            Signals = SignalHost
                .Create()
                .WithTimeProvider(timeProvider)
                .WithLoggerFactory(loggerFactory)
                .WithRecordingStore(recordingStore)
                .WithImmediateExecution(false)
                .Build();
        }

        public static UnityDebugHostBuilder Create() => new();

        public SignalHost Signals { get; }

        public DebugHttpServer? HttpServer => Volatile.Read(ref _httpServer);

        public bool IsStarted => _started && Volatile.Read(ref _disposed) == 0;

        public static bool IsDevelopmentAllowed() =>
            (Application.isEditor || UnityEngine.Debug.isDebugBuild) && System.Net.HttpListener.IsSupported;

        public UnityDebugHost Start()
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("UnityDebugHost is already started.");
            }

            DebugHttpServer? server = null;
            try
            {
                if (_enableHttpServer && IsDevelopmentAllowed())
                {
                    var builder = DebugHttpServer
                        .Create(Signals)
                        .WithMaxRequestsPerStep(UnityDebugHostBuilder.DefaultMaxHttpRequestsPerFrame);
                    _configureHttpServer?.Invoke(builder);
                    builder.WithAutoDispatch(false);
                    server = builder.Build();
                    server.Start();
                    Volatile.Write(ref _httpServer, server);
                    server = null;
                }

                _started = true;
            }
            catch
            {
                server?.Dispose();
                Interlocked.Exchange(ref _httpServer, null)?.Dispose();
                throw;
            }

            return this;
        }

        public int ProcessFrame()
        {
            if (Volatile.Read(ref _disposed) != 0 || !_started)
            {
                return 0;
            }

            var processed = 0;
            var httpServer = Volatile.Read(ref _httpServer);
            if (httpServer is not null)
            {
                processed += httpServer.ProcessPendingRequests(_maxHttpRequestsPerFrame);
            }

            processed += Signals.ProcessPending(_maxCommandsPerFrame);
            return processed;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _started = false;
            Interlocked.Exchange(ref _httpServer, null)?.Dispose();
            Signals.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                throw new ObjectDisposedException(nameof(UnityDebugHost));
            }
        }
    }
}
