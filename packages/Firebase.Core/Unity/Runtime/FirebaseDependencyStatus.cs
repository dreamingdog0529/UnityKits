namespace UnityKits.Firebase.Core
{
    public enum FirebaseDependencyStatus
    {
        Unknown = 0,
        Available = 1,
        UnavailableDisabled = 2,
        UnavailableInvalid = 3,
        UnavailableMissing = 4,
        UnavailablePermission = 5,
        UnavailableUpdateRequired = 6,
        UnavailableUpdating = 7,
        UnavailableOther = 8,
    }
}
