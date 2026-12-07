using System;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class CrashlyticsBuilder
    {
        private readonly ICrashlyticsBackend _backend;
        private int _bufferCapacity = BufferedCrashReporter.DefaultBufferCapacity;
        private bool? _collectionEnabled;
        private bool? _reportUncaughtExceptionsAsFatal;

        private CrashlyticsBuilder(ICrashlyticsBackend backend)
        {
            _backend = backend;
        }

        public static CrashlyticsBuilder Create(ICrashlyticsBackend backend)
        {
            if (backend is null)
                throw new ArgumentNullException(nameof(backend));

            return new CrashlyticsBuilder(backend);
        }

        public CrashlyticsBuilder WithBufferCapacity(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Buffer capacity must be positive.");

            _bufferCapacity = capacity;
            return this;
        }

        public CrashlyticsBuilder WithCollectionEnabled(bool enabled)
        {
            _collectionEnabled = enabled;
            return this;
        }

        public CrashlyticsBuilder WithReportUncaughtExceptionsAsFatal(bool enabled)
        {
            _reportUncaughtExceptionsAsFatal = enabled;
            return this;
        }

        public CrashlyticsCoordinator Build()
        {
            var reporter = new BufferedCrashReporter(_bufferCapacity);
            if (_collectionEnabled.HasValue)
                reporter.CollectionEnabled = _collectionEnabled.Value;
            if (_reportUncaughtExceptionsAsFatal.HasValue)
                reporter.ReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal.Value;

            return new CrashlyticsCoordinator(_backend, reporter);
        }
    }
}
