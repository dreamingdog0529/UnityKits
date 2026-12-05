using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Firebase;
using Microsoft.Extensions.Logging;

namespace UnityKits.Firebase.Core
{
    public sealed class FirebaseCoreInitializer : IFirebaseCoreInitializer
    {
        private const int DependencyCheckMaxAttempts = 10;
        private const int DependencyCheckRetryDelayMilliseconds = 500;

        private readonly object _gate = new();
        private readonly ILogger<FirebaseCoreInitializer>? _logger;
        private readonly AppOptions? _options;
        private bool _initialized;
        private UniTaskCompletionSource<bool>? _inFlight;

        public FirebaseCoreInitializer(ILogger<FirebaseCoreInitializer>? logger = null, AppOptions? options = null)
        {
            _logger = logger;
            _options = options;
        }

        public UniTask<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            UniTaskCompletionSource<bool> inFlight;
            bool startNew = false;

            lock (_gate)
            {
                if (_initialized)
                    return UniTask.FromResult(true);

                if (_inFlight == null)
                {
                    _inFlight = new UniTaskCompletionSource<bool>();
                    startNew = true;
                }

                inFlight = _inFlight;
            }

            if (startNew)
                RunInitializationAsync(inFlight).Forget();

            return inFlight.Task.AttachExternalCancellation(cancellationToken);
        }

        private async UniTaskVoid RunInitializationAsync(UniTaskCompletionSource<bool> tcs)
        {
            var succeeded = false;
            try
            {
                succeeded = await InitializeCoreAsync();
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to initialize Firebase");
            }

            lock (_gate)
            {
                if (succeeded)
                    _initialized = true;

                if (ReferenceEquals(_inFlight, tcs))
                    _inFlight = null;
            }

            tcs.TrySetResult(succeeded);
        }

        private async UniTask<bool> InitializeCoreAsync()
        {
            DependencyStatus dependencyStatus;
            try
            {
                dependencyStatus = await CheckDependenciesAsync();
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to check Firebase dependencies");
                return false;
            }

            if (dependencyStatus != DependencyStatus.Available)
            {
                _logger?.LogError("Could not resolve all Firebase dependencies: {DependencyStatus}", dependencyStatus);
                return false;
            }

            FirebaseApp app;
            try
            {
                app = _options != null ? FirebaseApp.Create(_options) : FirebaseApp.DefaultInstance;
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to create the Firebase app");
                return false;
            }

            return app != null;
        }

        private static async UniTask<DependencyStatus> CheckDependenciesAsync()
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await FirebaseApp.CheckAndFixDependenciesAsync().AsUniTask();
                }
                catch (InvalidOperationException) when (attempt < DependencyCheckMaxAttempts)
                {
                    // UniTask.Delay はプレイヤーループが止まると進まないため、背面起動でも待てる Task.Delay を使う
                    await Task.Delay(DependencyCheckRetryDelayMilliseconds);
                }
            }
        }
    }
}
