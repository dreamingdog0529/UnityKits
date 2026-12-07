using UnityEngine;

namespace UnityKits.Firebase.Crashlytics.Unity
{
    public sealed class UnityLogForwarderOptions
    {
        public bool IncludeInfoLogs { get; set; } = true;

        public bool IncludeWarnings { get; set; } = true;

        public bool IncludeStackTraceOnErrors { get; set; } = true;

        public UnityLogForwarderOptions WithInfoLogs(bool include)
        {
            IncludeInfoLogs = include;
            return this;
        }

        public UnityLogForwarderOptions WithWarnings(bool include)
        {
            IncludeWarnings = include;
            return this;
        }

        public UnityLogForwarderOptions WithStackTraceOnErrors(bool include)
        {
            IncludeStackTraceOnErrors = include;
            return this;
        }

        public bool ShouldForward(LogType type)
        {
            return type switch
            {
                LogType.Log => IncludeInfoLogs,
                LogType.Warning => IncludeWarnings,
                _ => true,
            };
        }
    }
}
