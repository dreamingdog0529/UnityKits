using System;
using System.Buffers;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Firebase.Core.Debug
{
    public static class FirebaseCoreDebugExtensions
    {
        private const string DefaultInstanceName = "default";
        private const string DefaultSectionName = "firebaseCore";

        public static IDisposable BindDebug(
            this IFirebaseCore core,
            SignalHost host,
            string? instanceName = null,
            string? sectionName = null
        )
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            var effectiveName = string.IsNullOrWhiteSpace(instanceName) ? DefaultInstanceName : instanceName!;
            var effectiveSection = sectionName
                ?? (
                    string.IsNullOrWhiteSpace(instanceName)
                        ? DefaultSectionName
                        : $"{DefaultSectionName}.{instanceName}"
                );
            if (string.IsNullOrWhiteSpace(effectiveSection))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return host.RegisterSection(new FirebaseCoreDebugSection(core, effectiveName, effectiveSection));
        }

        private sealed class FirebaseCoreDebugSection : ISignalSection
        {
            private readonly IFirebaseCore _core;
            private readonly string _instanceName;

            public FirebaseCoreDebugSection(IFirebaseCore core, string instanceName, string sectionName)
            {
                _core = core;
                _instanceName = instanceName;
                Name = sectionName;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var stats = _core.GetStats();
                var last = stats.LastResult;

                var buffer = new ArrayBufferWriter<byte>();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    writer.WriteString("instanceName", _instanceName);
                    writer.WriteString("state", FormatInitState(stats.State));
                    writer.WriteBoolean("isReady", stats.IsReady);
                    writer.WriteNumber("totalRuns", stats.TotalRuns);
                    writer.WriteNumber("totalDependencyCheckAttempts", stats.TotalDependencyCheckAttempts);
                    writer.WriteNumber("dedupHits", stats.DedupHits);
                    writer.WriteNumber("cacheHits", stats.CacheHits);
                    writer.WriteNumber("totalFailures", stats.TotalFailures);

                    if (last.HasValue)
                    {
                        var result = last.Value;
                        writer.WriteStartObject("lastResult");
                        writer.WriteBoolean("isSuccess", result.IsSuccess);
                        writer.WriteString("dependencyStatus", FormatDependencyStatus(result.DependencyStatus));
                        writer.WriteString("failureReason", FormatFailureReason(result.FailureReason));
                        writer.WriteNumber("attempts", result.Attempts);
                        writer.WriteNumber("durationMs", result.Duration.TotalMilliseconds);
                        if (result.ErrorMessage is not null)
                        {
                            writer.WriteString("errorMessage", result.ErrorMessage);
                        }
                        else
                        {
                            writer.WriteNull("errorMessage");
                        }

                        writer.WriteEndObject();
                    }
                    else
                    {
                        writer.WriteNull("lastResult");
                    }

                    writer.WriteEndObject();
                }

                using var document = JsonDocument.Parse(buffer.WrittenMemory);
                return document.RootElement.Clone();
            }

            private static string FormatInitState(FirebaseInitState state) =>
                state switch
                {
                    FirebaseInitState.NotStarted => nameof(FirebaseInitState.NotStarted),
                    FirebaseInitState.Initializing => nameof(FirebaseInitState.Initializing),
                    FirebaseInitState.Ready => nameof(FirebaseInitState.Ready),
                    FirebaseInitState.Failed => nameof(FirebaseInitState.Failed),
                    _ => state.ToString(),
                };

            private static string FormatDependencyStatus(FirebaseDependencyStatus status) =>
                status switch
                {
                    FirebaseDependencyStatus.Unknown => nameof(FirebaseDependencyStatus.Unknown),
                    FirebaseDependencyStatus.Available => nameof(FirebaseDependencyStatus.Available),
                    FirebaseDependencyStatus.UnavailableDisabled => nameof(
                        FirebaseDependencyStatus.UnavailableDisabled
                    ),
                    FirebaseDependencyStatus.UnavailableInvalid => nameof(FirebaseDependencyStatus.UnavailableInvalid),
                    FirebaseDependencyStatus.UnavailableMissing => nameof(FirebaseDependencyStatus.UnavailableMissing),
                    FirebaseDependencyStatus.UnavailablePermission => nameof(
                        FirebaseDependencyStatus.UnavailablePermission
                    ),
                    FirebaseDependencyStatus.UnavailableUpdateRequired => nameof(
                        FirebaseDependencyStatus.UnavailableUpdateRequired
                    ),
                    FirebaseDependencyStatus.UnavailableUpdating => nameof(
                        FirebaseDependencyStatus.UnavailableUpdating
                    ),
                    FirebaseDependencyStatus.UnavailableOther => nameof(FirebaseDependencyStatus.UnavailableOther),
                    _ => status.ToString(),
                };

            private static string FormatFailureReason(FirebaseInitFailureReason reason) =>
                reason switch
                {
                    FirebaseInitFailureReason.None => nameof(FirebaseInitFailureReason.None),
                    FirebaseInitFailureReason.Disabled => nameof(FirebaseInitFailureReason.Disabled),
                    FirebaseInitFailureReason.DependencyCheckFailed => nameof(
                        FirebaseInitFailureReason.DependencyCheckFailed
                    ),
                    FirebaseInitFailureReason.DependencyUnavailable => nameof(
                        FirebaseInitFailureReason.DependencyUnavailable
                    ),
                    FirebaseInitFailureReason.AppCreationFailed => nameof(FirebaseInitFailureReason.AppCreationFailed),
                    FirebaseInitFailureReason.TimedOut => nameof(FirebaseInitFailureReason.TimedOut),
                    FirebaseInitFailureReason.UnexpectedError => nameof(FirebaseInitFailureReason.UnexpectedError),
                    _ => reason.ToString(),
                };
        }
    }
}
