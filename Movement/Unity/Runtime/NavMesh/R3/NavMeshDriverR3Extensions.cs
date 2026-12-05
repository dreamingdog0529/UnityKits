using System;
using R3;

namespace UnityKits.Movement.NavMesh.R3
{
    public static class NavMeshDriverR3Extensions
    {
        public static Observable<bool> ObserveIsNavigating(this NavMeshDriver driver, bool replayCurrent = true)
        {
            if (driver == null)
            {
                throw new ArgumentNullException(nameof(driver));
            }

            return new NavMeshIsNavigatingObservable(driver, replayCurrent);
        }
    }
}
