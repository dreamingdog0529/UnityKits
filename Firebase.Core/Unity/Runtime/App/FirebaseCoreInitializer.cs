using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Firebase;
using UnityEngine;

namespace UnityKits.Firebase.Core
{
    public sealed class FirebaseCoreInitializer : IFirebaseCoreInitializer
    {
        private readonly object _gate = new();
        private bool _initialized;
        private UniTaskCompletionSource<bool>? _inFlight;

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

        private static async UniTask<bool> InitializeCoreAsync()
        {
            DependencyStatus dependencyStatus;
            try
            {
                dependencyStatus = await FirebaseApp.CheckAndFixDependenciesAsync().AsUniTask();
            }
            catch (Exception exception)
            {
                Debug.LogError($"Failed to check Firebase dependencies: {exception}");
                return false;
            }

            if (dependencyStatus != DependencyStatus.Available)
            {
                Debug.LogError($"Could not resolve all Firebase dependencies: {dependencyStatus}");
                return false;
            }

            _ = FirebaseApp.DefaultInstance;
            return true;
        }
    }
}
