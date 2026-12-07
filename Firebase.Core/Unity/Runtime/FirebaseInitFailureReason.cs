namespace UnityKits.Firebase.Core
{
    public enum FirebaseInitFailureReason
    {
        None = 0,
        Disabled = 1,
        DependencyCheckFailed = 2,
        DependencyUnavailable = 3,
        AppCreationFailed = 4,
        TimedOut = 5,
        UnexpectedError = 6,
    }
}
