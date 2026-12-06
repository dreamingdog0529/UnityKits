using System;
using UnityEngine;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnitySignalHost : IDisposable
    {
        private readonly UnitySignalHostOptions _options;
        private SignalHttpServer? _httpServer;
        private bool _started;
        private bool _disposed;

        public UnitySignalHost(UnitySignalHostOptions? options = null)
        {
            _options = options ?? new UnitySignalHostOptions();
            if (_options.MaxCommandsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxCommandsPerFrame must be at least 1.");
            }

            if (_options.MaxHttpRequestsPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxHttpRequestsPerFrame must be at least 1.");
            }

            Host = new SignalHost(
                new SignalHostOptions
                {
                    TimeProvider = _options.TimeProvider,
                    LoggerFactory = _options.LoggerFactory,
                    RecordingStore = _options.RecordingStore,
                    ImmediateExecution = false,
                }
            );
        }

        public SignalHost Host { get; }

        public SignalHttpServer? HttpServer => _httpServer;

        public bool IsStarted => _started && !_disposed;

        public static bool IsDevelopmentAllowed()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return true;
#else
            return Application.isEditor || Debug.isDebugBuild;
#endif
        }

        public void Start()
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("The Unity signal host has already been started.");
            }

            _started = true;
            if (_options.EnableHttpServer && IsDevelopmentAllowed())
            {
                _httpServer = new SignalHttpServer(Host, _options.HttpServer ?? new SignalHttpServerOptions());
                _httpServer.Start();
            }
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
                processed += _httpServer.ProcessPendingRequests(_options.MaxHttpRequestsPerFrame);
            }

            processed += Host.ProcessPending(_options.MaxCommandsPerFrame);

            if (_httpServer is not null)
            {
                processed += _httpServer.ProcessPendingRequests(_options.MaxHttpRequestsPerFrame);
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
