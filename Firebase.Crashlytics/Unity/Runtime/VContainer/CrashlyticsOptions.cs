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

        public bool CollectionEnabled { get; set; } = true;

        public bool ReportUncaughtExceptionsAsFatal { get; set; } = true;
    }
}
