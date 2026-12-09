using System;
using System.Buffers;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Firebase.Crashlytics.Debug
{
    public static class CrashlyticsDebugExtensions
    {
        private const string DefaultSectionName = "crashlytics";
        private const string DefaultControlPrefix = "crashlytics";
        private const string TestBreadcrumbMessage = "Debug test breadcrumb";

        public static IDisposable BindDebug(
            this ICrashReporter reporter,
            DebugHub hub,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix
        )
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            ValidateNames(sectionName, controlPrefix);

            var scope = hub.Scope().AddSection(sectionName, () => CaptureReporterSnapshot(reporter));
            AddReporterControls(scope, reporter, controlPrefix);
            return scope.Build();
        }

        public static IDisposable BindDebug(
            this CrashlyticsCoordinator coordinator,
            DebugHub hub,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix
        )
        {
            if (coordinator is null)
                throw new ArgumentNullException(nameof(coordinator));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            ValidateNames(sectionName, controlPrefix);

            var reporter = coordinator.BufferedReporter;
            var scope = hub.Scope().AddSection(sectionName, () => CaptureCoordinatorSnapshot(coordinator, reporter));
            AddReporterControls(scope, reporter, controlPrefix);
            scope.AddButton(
                $"{controlPrefix}.retryInit",
                () => coordinator.StartInBackground(),
                label: "Retry Initialize",
                isInteractable: () => coordinator.State == CrashlyticsInitializationState.Failed
            );
            return scope.Build();
        }

        private static void AddReporterControls(
            DebugRegistrationBuilder scope,
            ICrashReporter reporter,
            string controlPrefix
        )
        {
            scope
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
                    () => reporter.Log(TestBreadcrumbMessage),
                    label: "Send Test Log"
                );
        }

        private static JsonElement CaptureCoordinatorSnapshot(
            CrashlyticsCoordinator coordinator,
            BufferedCrashReporter reporter
        )
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("state", FormatState(coordinator.State));
                writer.WriteBoolean("isInitialized", coordinator.IsInitialized);
                writer.WriteNumber("attemptCount", coordinator.AttemptCount);
                writer.WriteBoolean("collectionEnabled", reporter.CollectionEnabled);
                writer.WriteBoolean("reportUncaughtExceptionsAsFatal", reporter.ReportUncaughtExceptionsAsFatal);
                writer.WriteBoolean("isBuffering", reporter.IsBuffering);
                writer.WriteBoolean("isActive", reporter.IsActive);
                writer.WriteNumber("bufferedCount", reporter.BufferedCount);
                writer.WriteNumber("bufferCapacity", reporter.BufferCapacity);
                writer.WriteNumber("droppedCount", reporter.DroppedCount);
                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return document.RootElement.Clone();
        }

        private static JsonElement CaptureReporterSnapshot(ICrashReporter reporter)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("reporterType", reporter.GetType().Name);
                writer.WriteBoolean("collectionEnabled", reporter.CollectionEnabled);
                writer.WriteBoolean("reportUncaughtExceptionsAsFatal", reporter.ReportUncaughtExceptionsAsFatal);

                if (reporter is BufferedCrashReporter buffered)
                {
                    writer.WriteBoolean("isBuffering", buffered.IsBuffering);
                    writer.WriteBoolean("isActive", buffered.IsActive);
                    writer.WriteNumber("bufferedCount", buffered.BufferedCount);
                    writer.WriteNumber("bufferCapacity", buffered.BufferCapacity);
                    writer.WriteNumber("droppedCount", buffered.DroppedCount);
                }

                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return document.RootElement.Clone();
        }

        private static string FormatState(CrashlyticsInitializationState state) =>
            state switch
            {
                CrashlyticsInitializationState.Uninitialized => nameof(CrashlyticsInitializationState.Uninitialized),
                CrashlyticsInitializationState.Initializing => nameof(CrashlyticsInitializationState.Initializing),
                CrashlyticsInitializationState.Succeeded => nameof(CrashlyticsInitializationState.Succeeded),
                CrashlyticsInitializationState.Failed => nameof(CrashlyticsInitializationState.Failed),
                _ => state.ToString(),
            };

        private static void ValidateNames(string sectionName, string controlPrefix)
        {
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
        }
    }
}
