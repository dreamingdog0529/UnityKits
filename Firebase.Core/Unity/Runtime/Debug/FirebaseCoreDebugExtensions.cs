using System;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Firebase.Core.Debug
{
    public static class FirebaseCoreDebugExtensions
    {
        public static IDisposable BindDebug(
            this IFirebaseCore core,
            DebugHub hub,
            string? instanceName = null,
            string? sectionName = null
        )
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            var effectiveName = string.IsNullOrWhiteSpace(instanceName) ? "default" : instanceName!;
            var effectiveSection = sectionName
                ?? (string.IsNullOrWhiteSpace(instanceName) ? "firebaseCore" : $"firebaseCore.{instanceName}");
            if (string.IsNullOrWhiteSpace(effectiveSection))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return hub.Register(new FirebaseCoreDebugSection(core, effectiveName, effectiveSection));
        }

        private sealed class FirebaseCoreDebugSection : IDebugSection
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

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        instanceName = _instanceName,
                        state = stats.State.ToString(),
                        isReady = stats.IsReady,
                        totalRuns = stats.TotalRuns,
                        totalDependencyCheckAttempts = stats.TotalDependencyCheckAttempts,
                        dedupHits = stats.DedupHits,
                        cacheHits = stats.CacheHits,
                        totalFailures = stats.TotalFailures,
                        lastResult = last.HasValue
                            ? new
                            {
                                isSuccess = last.Value.IsSuccess,
                                dependencyStatus = last.Value.DependencyStatus.ToString(),
                                failureReason = last.Value.FailureReason.ToString(),
                                attempts = last.Value.Attempts,
                                durationMs = last.Value.Duration.TotalMilliseconds,
                                errorMessage = last.Value.ErrorMessage,
                            }
                            : null,
                    }
                );
            }
        }
    }
}
