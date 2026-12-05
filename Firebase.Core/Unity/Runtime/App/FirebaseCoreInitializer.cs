using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Firebase;
using Microsoft.Extensions.Logging;

namespace UnityKits.Firebase.Core
{
    public sealed class FirebaseCoreInitializer : IFirebaseCoreInitializer
    {
        private readonly object _gate = new();
        private readonly ILogger<FirebaseCoreInitializer>? _logger;
        private bool _initialized;
        private UniTaskCompletionSource<bool>? _inFlight;

        public FirebaseCoreInitializer(ILogger<FirebaseCoreInitializer>? logger = null)
        {
            _logger = logger;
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
            var succeeded = await InitializeCoreAsync();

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
                dependencyStatus = await FirebaseApp.CheckAndFixDependenciesAsync().AsUniTask();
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

            _ = FirebaseApp.DefaultInstance;
            return true;
        }
    }
}
