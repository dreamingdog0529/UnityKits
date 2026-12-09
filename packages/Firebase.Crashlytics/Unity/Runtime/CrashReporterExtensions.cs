using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnityKits.Firebase.Crashlytics
{
    public static class CrashReporterExtensions
    {
        public static void SetCustomKey(this ICrashReporter reporter, string key, bool value)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetCustomKey(key, value ? "true" : "false");
        }

        public static void SetCustomKey(this ICrashReporter reporter, string key, int value)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetCustomKey(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetCustomKey(this ICrashReporter reporter, string key, long value)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetCustomKey(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetCustomKey(this ICrashReporter reporter, string key, float value)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetCustomKey(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetCustomKey(this ICrashReporter reporter, string key, double value)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetCustomKey(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetCustomKeys(this ICrashReporter reporter, IEnumerable<KeyValuePair<string, string>> keys)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));
            if (keys is null)
                throw new ArgumentNullException(nameof(keys));

            foreach (var pair in keys)
                reporter.SetCustomKey(pair.Key, pair.Value);
        }

        public static void ClearUserId(this ICrashReporter reporter)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            reporter.SetUserId(string.Empty);
        }
    }
}
