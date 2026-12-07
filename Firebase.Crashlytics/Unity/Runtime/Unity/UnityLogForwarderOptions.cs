using UnityEngine;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class UnityLogForwarderOptions
    {
        public bool IncludeInfoLogs { get; set; } = true;

        public bool IncludeWarnings { get; set; } = true;

        public bool IncludeStackTraceOnErrors { get; set; } = true;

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
