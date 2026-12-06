using System;
using R3;

namespace UnityKits.Pathfinding.R3
{
    public static class PathfindingR3Extensions
    {
        public static Observable<PathCompletedEventArgs> ObservePathCompleted(this PathfindingWorld world)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return Observable.FromEvent<PathCompletedEventArgs>(h => world.PathCompleted += h, h => world.PathCompleted -= h);
        }

        public static Observable<PathInvalidatedEventArgs> ObservePathInvalidated(this PathfindingWorld world)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return Observable.FromEvent<PathInvalidatedEventArgs>(h => world.PathInvalidated += h, h => world.PathInvalidated -= h);
        }

        public static Observable<uint> ObserveVolumeUpdated(this PathfindingWorld world)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return Observable.FromEvent<uint>(h => world.VolumeUpdated += h, h => world.VolumeUpdated -= h);
        }
    }
}
