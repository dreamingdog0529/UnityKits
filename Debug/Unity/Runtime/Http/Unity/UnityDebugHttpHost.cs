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
        private int _disposed;

        private UnityDebugHttpHost(DebugHttpServer server, GameObject runnerObject, ILogger<UnityDebugHttpHost> logger)
        {
            _server = server;
            _runnerObject = runnerObject;
            _logger = logger;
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

            var effectiveOptions = options is null
                ? new DebugHttpOptions { AutoDispatch = false }
                : new DebugHttpOptions
                {
                    Host = options.Host,
                    Port = options.Port,
                    BearerToken = options.BearerToken,
                    MaxRequestBodyBytes = options.MaxRequestBodyBytes,
                    RequestTimeout = options.RequestTimeout,
                    AutoDispatch = false,
                };

            var server = DebugHttpServer.Start(hub, effectiveOptions);
            GameObject? runnerObject = null;
            try
            {
                runnerObject = new GameObject(nameof(UnityDebugHttpHost)) { hideFlags = HideFlags.HideAndDontSave };
                if (Application.isPlaying)
                {
                    UnityEngine.Object.DontDestroyOnLoad(runnerObject);
                }

                var runner = runnerObject.AddComponent<PumpRunner>();
                runner.Initialize(server, maxRequestsPerFrame);

                var effectiveLogger = logger ?? NullLogger<UnityDebugHttpHost>.Instance;
                effectiveLogger.LogInformation("UnityDebugHttpHost started at {BaseUri}", server.BaseUri);
                return new UnityDebugHttpHost(server, runnerObject, effectiveLogger);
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

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _server.Dispose();
            if (_runnerObject != null)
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
            private DebugHttpServer? _server;
            private int _maxRequestsPerFrame;

            public void Initialize(DebugHttpServer server, int maxRequestsPerFrame)
            {
                _server = server;
                _maxRequestsPerFrame = maxRequestsPerFrame;
            }

            private void Update()
            {
                _server?.Pump(_maxRequestsPerFrame);
            }
        }
    }
}
