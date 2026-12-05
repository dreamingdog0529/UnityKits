namespace UnityKits.Firebase.Crashlytics.VContainer
{
    public sealed class CrashlyticsOptions
    {
#if UNITY_EDITOR
        public bool Enabled { get; set; }
#else
        public bool Enabled { get; set; } = true;
#endif

        public bool LogToConsoleWhenDisabled { get; set; } = true;
    }
}
