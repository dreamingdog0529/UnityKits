using System;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;

namespace UnityKits.Debug.Http.Unity
{
    // DebugHttpServer に届いた外部 HTTP リクエストを Unity メインスレッドの Update で安全に処理するホスト
    public sealed class UnityDebugHttpHost : IDisposable
    {
        private readonly DebugHttpServer _server;
        private readonly GameObject _runnerObject;
        private readonly ILogger<UnityDebugHttpHost> _logger;
        private readonly int _mainThreadId;
        private int _disposed;

        private UnityDebugHttpHost(
            DebugHttpServer server,
            GameObject runnerObject,
            ILogger<UnityDebugHttpHost> logger,
            int mainThreadId
        )
        {
            _server = server;
            _runnerObject = runnerObject;
            _logger = logger;
            _mainThreadId = mainThreadId;
        }

        public Uri BaseUri => _server.BaseUri!;

        public int BoundPort => _server.BoundPort;

        public bool IsRunning => Volatile.Read(ref _disposed) == 0 && _server.IsRunning;

        public static UnityDebugHttpHost Start(
            DebugHub hub,
            Action<DebugHttpOptions> configure,
            ILogger<UnityDebugHttpHost>? logger = null,
            int maxRequestsPerFrame = 64
        )
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            var options = new DebugHttpOptions();
            configure(options);
            return Start(hub, options, logger, maxRequestsPerFrame);
        }

        public static UnityDebugHttpHost Start(
            DebugHub hub,
            DebugHttpOptions? options = null,
            ILogger<UnityDebugHttpHost>? logger = null,
            int maxRequestsPerFrame = 64
        )
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (maxRequestsPerFrame <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestsPerFrame),
                    maxRequestsPerFrame,
                    "maxRequestsPerFrame must be positive."
                );

            var mainThreadId = Environment.CurrentManagedThreadId;
            var effectiveOptions = options is null
                ? new DebugHttpOptions { AutoDispatch = false }
                : options.Clone(autoDispatchOverride: false);

            var server = DebugHttpServer.Start(hub, effectiveOptions);
            GameObject? runnerObject = null;
            try
            {
                runnerObject = new GameObject(nameof(UnityDebugHttpHost)) { hideFlags = HideFlags.HideAndDontSave };
                if (Application.isPlaying)
                {
                    UnityEngine.Object.DontDestroyOnLoad(runnerObject);
                }

                var effectiveLogger = logger ?? NullLogger<UnityDebugHttpHost>.Instance;
                var host = new UnityDebugHttpHost(server, runnerObject, effectiveLogger, mainThreadId);
                var runner = runnerObject.AddComponent<PumpRunner>();
                runner.Initialize(host, server, maxRequestsPerFrame);

                effectiveLogger.LogInformation("UnityDebugHttpHost started at {BaseUri}", server.BaseUri);
                return host;
            }
            catch
            {
                server.Dispose();
                if (runnerObject != null)
                {
                    DestroyRunner(runnerObject);
                }

                throw;
            }
        }

        public void Dispose() => DisposeCore(destroyRunner: true);

        private void DisposeCore(bool destroyRunner)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _server.Dispose();
            if (destroyRunner && Environment.CurrentManagedThreadId == _mainThreadId && _runnerObject != null)
            {
                DestroyRunner(_runnerObject);
            }

            _logger.LogInformation("UnityDebugHttpHost stopped.");
        }

        private static void DestroyRunner(GameObject runnerObject)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(runnerObject);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(runnerObject);
            }
        }

        private sealed class PumpRunner : MonoBehaviour
        {
            private UnityDebugHttpHost? _host;
            private DebugHttpServer? _server;
            private int _maxRequestsPerFrame;

            public void Initialize(UnityDebugHttpHost host, DebugHttpServer server, int maxRequestsPerFrame)
            {
                _host = host;
                _server = server;
                _maxRequestsPerFrame = maxRequestsPerFrame;
            }

            private void Update()
            {
                if (_host is not null && Volatile.Read(ref _host._disposed) != 0)
                {
                    DestroyRunner(gameObject);
                    return;
                }

                _server?.Pump(_maxRequestsPerFrame);
            }

            private void OnApplicationQuit() => ShutdownHost();

            private void OnDestroy() => ShutdownHost();

            private void ShutdownHost()
            {
                if (_host is not null)
                {
                    _host.DisposeCore(destroyRunner: false);
                }
                else
                {
                    _server?.Dispose();
                }
            }
        }
    }
}
