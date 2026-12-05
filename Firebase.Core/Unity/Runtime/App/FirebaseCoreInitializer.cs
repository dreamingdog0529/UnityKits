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
        private UniTask<bool>? _initialization;

        public UniTask<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            UniTask<bool> initialization;
            lock (_gate)
            {
                _initialization ??= InitializeAsync();
                initialization = _initialization.Value;
            }

            return initialization.AttachExternalCancellation(cancellationToken);
        }

        private static async UniTask<bool> InitializeAsync()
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
