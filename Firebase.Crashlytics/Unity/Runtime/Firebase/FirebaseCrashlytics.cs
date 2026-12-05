using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Firebase;
using UnityEngine;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public static class FirebaseCrashlytics
    {
        public static async UniTask<CrashlyticsInitializationResult> InitializeAsync(CancellationToken cancellationToken = default)
        {
            DependencyStatus dependencyStatus;
            try
            {
                dependencyStatus = await FirebaseApp.CheckAndFixDependenciesAsync().AsUniTask().AttachExternalCancellation(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Debug.LogError($"Failed to check Firebase dependencies: {exception}");
                return new CrashlyticsInitializationResult(false, NullCrashReporter.Instance);
            }

            if (dependencyStatus != DependencyStatus.Available)
            {
                Debug.LogError($"Could not resolve all Firebase dependencies: {dependencyStatus}");
                return new CrashlyticsInitializationResult(false, NullCrashReporter.Instance);
            }

            _ = FirebaseApp.DefaultInstance;

            var reporter = new FirebaseCrashlyticsReporter();
            reporter.ReportUncaughtExceptionsAsFatal = true;
            return new CrashlyticsInitializationResult(true, reporter);
        }
    }
}
