using System;
using System.Threading;
using System.Threading.Tasks;
using Firebase;
using Microsoft.Extensions.Logging;
using UnityEngine;

namespace UnityKits.Firebase.Core.App
{
    public sealed class FirebaseAppBackend : IFirebaseBackend
    {
        private readonly AppOptions? _options;
        private readonly string? _appName;
        private readonly LogLevel? _logLevel;
        private volatile FirebaseApp? _appInstance;

        public FirebaseAppBackend(AppOptions? options = null, string? appName = null, LogLevel? logLevel = null)
        {
            if (appName is not null && string.IsNullOrWhiteSpace(appName))
            {
                throw new ArgumentException("App name must not be empty or whitespace.", nameof(appName));
            }

            if (appName is not null && options is null)
            {
                throw new ArgumentNullException(
                    nameof(options),
                    "AppOptions must be provided when specifying an app name."
                );
            }

            _options = options;
            _appName = appName;
            _logLevel = logLevel;
        }

        public static FirebaseAppBackend Default { get; } = new();

        public FirebaseApp? AppInstance
        {
            get => _appInstance;
            private set => _appInstance = value;
        }

        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        private static void ResetDefault()
        {
            Default.AppInstance = null;
        }

        public static FirebaseCoreBuilder CreateCore(
            AppOptions? options = null,
            string? appName = null,
            LogLevel? logLevel = null,
            ILogger<FirebaseAppBackend>? logger = null
        )
        {
            var backend =
                options is null && appName is null && !logLevel.HasValue
                    ? Default
                    : new FirebaseAppBackend(options, appName, logLevel);

            var builder = FirebaseCore.Create(backend);
            if (logger is not null)
            {
                builder.WithFailureHandler(result =>
                {
                    if (result.Exception is not null)
                    {
                        logger.LogError(
                            result.Exception,
                            "Firebase initialization failed ({FailureReason}, {DependencyStatus}): {ErrorMessage}",
                            result.FailureReason,
                            result.DependencyStatus,
                            result.ErrorMessage
                        );
                    }
                    else
                    {
                        logger.LogError(
                            "Firebase initialization failed ({FailureReason}, {DependencyStatus}): {ErrorMessage}",
                            result.FailureReason,
                            result.DependencyStatus,
                            result.ErrorMessage
                        );
                    }
                });
            }

            return builder;
        }

        public async ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checkTask = FirebaseApp.CheckAndFixDependenciesAsync();
            DependencyStatus status;
            if (checkTask.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                status = await checkTask;
            }
            else
            {
                var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (
                    cancellationToken.Register(
                        static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                        cancelTcs
                    )
                )
                {
                    var completed = await Task.WhenAny(checkTask, cancelTcs.Task);
                    if (!ReferenceEquals(completed, checkTask))
                    {
                        ObserveDetachedTask(checkTask);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }

                status = await checkTask;
            }

            return MapDependencyStatus(status);
        }

        public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_logLevel.HasValue)
            {
                FirebaseApp.LogLevel = _logLevel.Value;
            }

            FirebaseApp? app;
            if (_options is not null && _appName is not null)
            {
                app = FirebaseApp.GetInstance(_appName) ?? FirebaseApp.Create(_options, _appName);
            }
            else if (_options is not null)
            {
                app = FirebaseApp.DefaultInstance ?? FirebaseApp.Create(_options);
            }
            else
            {
                app = FirebaseApp.DefaultInstance;
            }

            AppInstance = app;
            return new ValueTask<bool>(app is not null);
        }

        private static void ObserveDetachedTask(Task task)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        internal static FirebaseDependencyStatus MapDependencyStatus(DependencyStatus status) =>
            status switch
            {
                DependencyStatus.Available => FirebaseDependencyStatus.Available,
                DependencyStatus.UnavailableDisabled => FirebaseDependencyStatus.UnavailableDisabled,
                DependencyStatus.UnavailableInvalid => FirebaseDependencyStatus.UnavailableInvalid,
                DependencyStatus.UnavilableMissing => FirebaseDependencyStatus.UnavailableMissing,
                DependencyStatus.UnavailablePermission => FirebaseDependencyStatus.UnavailablePermission,
                DependencyStatus.UnavailableUpdaterequired => FirebaseDependencyStatus.UnavailableUpdateRequired,
                DependencyStatus.UnavailableUpdating => FirebaseDependencyStatus.UnavailableUpdating,
                DependencyStatus.UnavailableOther => FirebaseDependencyStatus.UnavailableOther,
                _ => FirebaseDependencyStatus.Unknown,
            };
    }
}
