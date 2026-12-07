using System;

namespace UnityKits.Firebase.Crashlytics.VContainer
{
    public sealed class CrashlyticsOptions
    {
        private int _bufferCapacity = BufferedCrashReporter.DefaultBufferCapacity;

#if UNITY_EDITOR
        public bool Enabled { get; set; }
#else
        public bool Enabled { get; set; } = true;
#endif

        public bool LogToConsoleWhenDisabled { get; set; } = true;

        public int BufferCapacity
        {
            get => _bufferCapacity;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Buffer capacity must be positive.");

                _bufferCapacity = value;
            }
        }

        public bool ReportUncaughtExceptionsAsFatal { get; set; } = true;

        public CrashlyticsOptions WithEnabled(bool enabled)
        {
            Enabled = enabled;
            return this;
        }

        public CrashlyticsOptions WithConsoleFallback(bool enabled)
        {
            LogToConsoleWhenDisabled = enabled;
            return this;
        }

        public CrashlyticsOptions WithBufferCapacity(int capacity)
        {
            BufferCapacity = capacity;
            return this;
        }

        public CrashlyticsOptions WithReportUncaughtExceptionsAsFatal(bool enabled)
        {
            ReportUncaughtExceptionsAsFatal = enabled;
            return this;
        }
    }
}
