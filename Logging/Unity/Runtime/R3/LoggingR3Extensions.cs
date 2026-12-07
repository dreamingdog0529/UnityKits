using System;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    public static class LoggingR3Extensions
    {
        public static Observable<LogEntry> ObserveAdded(this LogBuffer buffer)
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return new LogBufferAddedObservable(buffer);
        }

        public static Observable<Unit> ObserveCleared(this LogBuffer buffer)
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return new LogBufferClearedObservable(buffer);
        }

        public static Observable<LogLevel> ObserveMinimumLevel(this LogLevelFilter filter, bool replayCurrent = true)
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return new LogLevelFilterMinimumLevelObservable(filter, replayCurrent);
        }

        public static Observable<Unit> ObserveChanged(this LogLevelFilter filter)
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return new LogLevelFilterChangedObservable(filter);
        }
    }
}
