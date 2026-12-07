using System;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Firebase.Crashlytics.Debug
{
    public static class CrashlyticsDebugExtensions
    {
        public static IDisposable BindDebug(
            this ICrashReporter reporter,
            DebugHub hub,
            string sectionName = "crashlytics",
            string controlPrefix = "crashlytics"
        )
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            ValidateNames(sectionName, controlPrefix);

            return hub.Scope()
                .AddSection(sectionName, () => CaptureReporterSnapshot(reporter))
                .AddToggle(
                    $"{controlPrefix}.collectionEnabled",
                    () => reporter.CollectionEnabled,
                    value => reporter.CollectionEnabled = value,
                    label: "Collection Enabled"
                )
                .AddToggle(
                    $"{controlPrefix}.reportUncaughtAsFatal",
                    () => reporter.ReportUncaughtExceptionsAsFatal,
                    value => reporter.ReportUncaughtExceptionsAsFatal = value,
                    label: "Report Uncaught As Fatal"
                )
                .AddButton(
                    $"{controlPrefix}.testLog",
                    () => reporter.Log("Debug test breadcrumb"),
                    label: "Send Test Log"
                )
                .Build();
        }

        public static IDisposable BindDebug(
            this CrashlyticsCoordinator coordinator,
            DebugHub hub,
            string sectionName = "crashlytics",
            string controlPrefix = "crashlytics"
        )
        {
            if (coordinator is null)
                throw new ArgumentNullException(nameof(coordinator));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            ValidateNames(sectionName, controlPrefix);

            var reporter = coordinator.BufferedReporter;
            return hub.Scope()
                .AddSection(sectionName, () =>
                    JsonSerializer.SerializeToElement(
                        new
                        {
                            state = coordinator.State.ToString(),
                            isInitialized = coordinator.IsInitialized,
                            attemptCount = coordinator.AttemptCount,
                            collectionEnabled = reporter.CollectionEnabled,
                            reportUncaughtExceptionsAsFatal = reporter.ReportUncaughtExceptionsAsFatal,
                            isBuffering = reporter.IsBuffering,
                            isActive = reporter.IsActive,
                            bufferedCount = reporter.BufferedCount,
                            bufferCapacity = reporter.BufferCapacity,
                            droppedCount = reporter.DroppedCount,
                        }
                    )
                )
                .AddToggle(
                    $"{controlPrefix}.collectionEnabled",
                    () => reporter.CollectionEnabled,
                    value => reporter.CollectionEnabled = value,
                    label: "Collection Enabled"
                )
                .AddToggle(
                    $"{controlPrefix}.reportUncaughtAsFatal",
                    () => reporter.ReportUncaughtExceptionsAsFatal,
                    value => reporter.ReportUncaughtExceptionsAsFatal = value,
                    label: "Report Uncaught As Fatal"
                )
                .AddButton(
                    $"{controlPrefix}.testLog",
                    () => reporter.Log("Debug test breadcrumb"),
                    label: "Send Test Log"
                )
                .AddButton(
                    $"{controlPrefix}.retryInit",
                    () => coordinator.StartInBackground(),
                    label: "Retry Initialize",
                    isInteractable: () => coordinator.State == CrashlyticsInitializationState.Failed
                )
                .Build();
        }

        private static JsonElement CaptureReporterSnapshot(ICrashReporter reporter)
        {
            if (reporter is BufferedCrashReporter buffered)
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        reporterType = reporter.GetType().Name,
                        collectionEnabled = buffered.CollectionEnabled,
                        reportUncaughtExceptionsAsFatal = buffered.ReportUncaughtExceptionsAsFatal,
                        isBuffering = buffered.IsBuffering,
                        isActive = buffered.IsActive,
                        bufferedCount = buffered.BufferedCount,
                        bufferCapacity = buffered.BufferCapacity,
                        droppedCount = buffered.DroppedCount,
                    }
                );
            }

            return JsonSerializer.SerializeToElement(
                new
                {
                    reporterType = reporter.GetType().Name,
                    collectionEnabled = reporter.CollectionEnabled,
                    reportUncaughtExceptionsAsFatal = reporter.ReportUncaughtExceptionsAsFatal,
                }
            );
        }

        private static void ValidateNames(string sectionName, string controlPrefix)
        {
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
        }
    }
}
