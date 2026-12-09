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

        private DebugHub? _debugHub;
        private bool _bindSignalHostSection = true;
        private string _signalSectionName = "signals";
        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _enableHttpServer;
        private Action<DebugHttpServerBuilder>? _configureHttpServer;
        private int _maxCommandsPerFrame = DefaultMaxCommandsPerFrame;
        private int? _maxHttpRequestsPerFrame;

        internal UnityDebugHostBuilder() { }

        public UnityDebugHostBuilder WithDebugHub(DebugHub debugHub)
        {
            _debugHub = debugHub ?? throw new ArgumentNullException(nameof(debugHub));
            return this;
        }

        public UnityDebugHostBuilder WithBindSignalHostSection(bool enabled = true, string sectionName = "signals")
        {
            if (enabled && string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            _bindSignalHostSection = enabled;
            _signalSectionName = sectionName;
            return this;
        }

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
                    "MaxCommandsPerFrame must be at least 1."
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
                    "MaxHttpRequestsPerFrame must be at least 1."
                );
            }

            _maxHttpRequestsPerFrame = maxHttpRequestsPerFrame;
            return this;
        }

        public UnityDebugHost Build() =>
            new UnityDebugHost(
                _debugHub ?? new DebugHub(),
                _bindSignalHostSection,
                _signalSectionName,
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
        private IDisposable? _signalSectionBinding;
        private DebugHttpServer? _httpServer;
        private bool _started;
        private bool _disposed;

        public UnityDebugHost()
            : this(
                new DebugHub(),
                true,
                "signals",
                TimeProvider.System,
                null,
                null,
                false,
                null,
                UnityDebugHostBuilder.DefaultMaxCommandsPerFrame,
                null
            ) { }

        internal UnityDebugHost(
            DebugHub debugHub,
            bool bindSignalHostSection,
            string signalSectionName,
            TimeProvider timeProvider,
            ILoggerFactory? loggerFactory,
            ISignalRecordingStore? recordingStore,
            bool enableHttpServer,
            Action<DebugHttpServerBuilder>? configureHttpServer,
            int maxCommandsPerFrame,
            int? maxHttpRequestsPerFrame
        )
        {
            Hub = debugHub;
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

            if (bindSignalHostSection && !Hub.Sections.Contains(signalSectionName))
            {
                _signalSectionBinding = Hub.BindSignalHost(Signals, signalSectionName);
            }
        }

        public static UnityDebugHostBuilder Create() => new UnityDebugHostBuilder();

        public DebugHub Hub { get; }

        public SignalHost Signals { get; }

        public DebugHttpServer? HttpServer => Volatile.Read(ref _httpServer);

        public bool IsStarted => _started && !Volatile.Read(ref _disposed);

        public static bool IsDevelopmentAllowed() =>
            (Application.isEditor || UnityEngine.Debug.isDebugBuild) && System.Net.HttpListener.IsSupported;

        public UnityDebugHost Start()
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("The Unity debug host has already been started.");
            }

            DebugHttpServer? server = null;
            try
            {
                if (_enableHttpServer && IsDevelopmentAllowed())
                {
                    var serverBuilder = DebugHttpServer
                        .Create(Hub, Signals)
                        .WithMaxRequestsPerStep(UnityDebugHostBuilder.DefaultMaxHttpRequestsPerFrame);
                    _configureHttpServer?.Invoke(serverBuilder);
                    serverBuilder.WithAutoDispatch(false);
                    server = serverBuilder.Build();
                    server.Start();
                    Volatile.Write(ref _httpServer, server);
                    server = null;
                }

                _started = true;
            }
            catch
            {
                server?.Dispose();
                var startedServer = Interlocked.Exchange(ref _httpServer, null);
                startedServer?.Dispose();

                throw;
            }

            return this;
        }

        public int ProcessFrame()
        {
            if (Volatile.Read(ref _disposed) || !_started)
            {
                return 0;
            }

            var httpServer = Volatile.Read(ref _httpServer);
            var httpProcessed = 0;
            var processed = 0;
            if (httpServer is not null)
            {
                httpProcessed = httpServer.ProcessPendingRequests(_maxHttpRequestsPerFrame);
                processed += httpProcessed;
            }

            processed += Signals.ProcessPending(_maxCommandsPerFrame);

            httpServer = Volatile.Read(ref _httpServer);
            if (httpServer is not null && !Volatile.Read(ref _disposed))
            {
                if (_maxHttpRequestsPerFrame.HasValue)
                {
                    var remainingHttpBudget = _maxHttpRequestsPerFrame.Value - httpProcessed;
                    if (remainingHttpBudget > 0)
                    {
                        processed += httpServer.ProcessPendingRequests(remainingHttpBudget);
                    }
                }
                else
                {
                    processed += httpServer.ProcessPendingRequests();
                }
            }

            return processed;
        }

        public void Dispose()
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            Volatile.Write(ref _disposed, true);
            _started = false;

            var httpServer = Interlocked.Exchange(ref _httpServer, null);
            httpServer?.Dispose();

            _signalSectionBinding?.Dispose();
            _signalSectionBinding = null;

            Signals.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed))
            {
                throw new ObjectDisposedException(nameof(UnityDebugHost));
            }
        }
    }
}
