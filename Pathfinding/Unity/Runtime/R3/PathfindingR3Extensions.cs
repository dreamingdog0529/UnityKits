using System;
using R3;

namespace UnityKits.Pathfinding.R3
{
    public static class PathfindingR3Extensions
    {
        public static Observable<PathCompletedEventArgs> ObservePathCompleted(this IPathfindingWorld world)
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new EventObservable<PathCompletedEventArgs>(
                h => world.PathCompleted += h,
                h => world.PathCompleted -= h
            );
        }

        public static Observable<PathInvalidatedEventArgs> ObservePathInvalidated(this IPathfindingWorld world)
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new EventObservable<PathInvalidatedEventArgs>(
                h => world.PathInvalidated += h,
                h => world.PathInvalidated -= h
            );
        }

        public static Observable<uint> ObserveVolumeUpdated(this IPathfindingWorld world)
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new EventObservable<uint>(h => world.VolumeUpdated += h, h => world.VolumeUpdated -= h);
        }

        public static Observable<uint> ObserveWorldVersion(this IPathfindingWorld world, bool replayCurrent = true)
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new WorldVersionObservable(world, replayCurrent);
        }

        private sealed class EventObservable<T> : Observable<T>
        {
            private readonly Action<Action<T>> _subscribe;
            private readonly Action<Action<T>> _unsubscribe;

            public EventObservable(Action<Action<T>> subscribe, Action<Action<T>> unsubscribe)
            {
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                void Handler(T value) => observer.OnNext(value);
                _subscribe(Handler);
                return Disposable.Create((_unsubscribe, (Action<T>)Handler), static state =>
                    state._unsubscribe(state.Item2)
                );
            }
        }

        private sealed class WorldVersionObservable : Observable<uint>
        {
            private readonly IPathfindingWorld _world;
            private readonly bool _replayCurrent;

            public WorldVersionObservable(IPathfindingWorld world, bool replayCurrent)
            {
                _world = world;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<uint> observer)
            {
                if (_replayCurrent)
                {
                    observer.OnNext(_world.WorldVersion);
                }

                void Handler(uint version) => observer.OnNext(version);
                _world.VolumeUpdated += Handler;
                return Disposable.Create((_world, (Action<uint>)Handler), static state =>
                    state._world.VolumeUpdated -= state.Item2
                );
            }
        }
    }
}
