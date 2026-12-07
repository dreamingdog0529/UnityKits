using System;
using R3;

namespace UnityKits.Debug
{
    public static class DebugR3Extensions
    {
        public static Observable<Unit> ObserveChanged(this DebugSectionRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new UnitEventObservable(h => registry.Changed += h, h => registry.Changed -= h);
        }

        public static Observable<IDebugSection> ObserveSectionRegistered(this DebugSectionRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new EventObservable<IDebugSection>(
                h => registry.SectionRegistered += h,
                h => registry.SectionRegistered -= h
            );
        }

        public static Observable<IDebugSection> ObserveSectionUnregistered(this DebugSectionRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new EventObservable<IDebugSection>(
                h => registry.SectionUnregistered += h,
                h => registry.SectionUnregistered -= h
            );
        }

        public static Observable<Unit> ObserveChanged(this DebugControlRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new UnitEventObservable(h => registry.Changed += h, h => registry.Changed -= h);
        }

        public static Observable<DebugControl> ObserveControlRegistered(this DebugControlRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new EventObservable<DebugControl>(
                h => registry.ControlRegistered += h,
                h => registry.ControlRegistered -= h
            );
        }

        public static Observable<DebugControl> ObserveControlUnregistered(this DebugControlRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new EventObservable<DebugControl>(
                h => registry.ControlUnregistered += h,
                h => registry.ControlUnregistered -= h
            );
        }

        public static Observable<DebugControlExecution> ObserveControlExecuted(this DebugControlRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            return new EventObservable<DebugControlExecution>(
                h => registry.ControlExecuted += h,
                h => registry.ControlExecuted -= h
            );
        }

        public static Observable<Unit> ObserveChanged(this DebugHub hub)
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));

            return new UnitEventObservable(h => hub.Changed += h, h => hub.Changed -= h);
        }

        public static Observable<DebugSnapshot> ObserveSnapshotCaptured(this DebugHub hub)
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));

            return new EventObservable<DebugSnapshot>(h => hub.SnapshotCaptured += h, h => hub.SnapshotCaptured -= h);
        }

        public static Observable<DebugControlExecution> ObserveControlExecuted(this DebugHub hub)
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));

            return new EventObservable<DebugControlExecution>(
                h => hub.ControlExecuted += h,
                h => hub.ControlExecuted -= h
            );
        }
    }
}
