using System;

namespace UnityKits.Pathfinding
{
    public readonly ref struct PathResultView
    {
        public PathStatus Status { get; }
        public ReadOnlySpan<PathWaypoint> Waypoints { get; }

        public PathResultView(PathStatus status, ReadOnlySpan<PathWaypoint> waypoints)
        {
            Status = status;
            Waypoints = waypoints;
        }

        public int Count => Waypoints.Length;
    }

    public readonly struct PathQueryResult
    {
        public static readonly PathQueryResult EmptyCancelled = new(
            PathStatus.Cancelled,
            ReadOnlyMemory<PathWaypoint>.Empty
        );

        public PathStatus Status { get; }
        public ReadOnlyMemory<PathWaypoint> Waypoints { get; }
        public int Count => Waypoints.Length;
        public bool IsSuccess => Status == PathStatus.Complete || Status == PathStatus.Partial;

        public PathQueryResult(PathStatus status, ReadOnlyMemory<PathWaypoint> waypoints)
        {
            Status = status;
            Waypoints = waypoints;
        }
    }

    public readonly struct PathCompletedEventArgs : IEquatable<PathCompletedEventArgs>
    {
        public PathRequestHandle Handle { get; }
        public PathStatus Status { get; }
        public int WaypointCount { get; }

        public PathCompletedEventArgs(PathRequestHandle handle, PathStatus status, int waypointCount)
        {
            Handle = handle;
            Status = status;
            WaypointCount = waypointCount;
        }

        public bool Equals(PathCompletedEventArgs other) =>
            Handle.Equals(other.Handle) && Status == other.Status && WaypointCount == other.WaypointCount;

        public override bool Equals(object? obj) => obj is PathCompletedEventArgs other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Handle, Status, WaypointCount);

        public static bool operator ==(PathCompletedEventArgs left, PathCompletedEventArgs right) => left.Equals(right);

        public static bool operator !=(PathCompletedEventArgs left, PathCompletedEventArgs right) =>
            !left.Equals(right);
    }

    public readonly struct PathInvalidatedEventArgs : IEquatable<PathInvalidatedEventArgs>
    {
        public PathRequestHandle Handle { get; }
        public uint WorldVersion { get; }

        public PathInvalidatedEventArgs(PathRequestHandle handle, uint worldVersion)
        {
            Handle = handle;
            WorldVersion = worldVersion;
        }

        public bool Equals(PathInvalidatedEventArgs other) =>
            Handle.Equals(other.Handle) && WorldVersion == other.WorldVersion;

        public override bool Equals(object? obj) => obj is PathInvalidatedEventArgs other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Handle, WorldVersion);

        public static bool operator ==(PathInvalidatedEventArgs left, PathInvalidatedEventArgs right) =>
            left.Equals(right);

        public static bool operator !=(PathInvalidatedEventArgs left, PathInvalidatedEventArgs right) =>
            !left.Equals(right);
    }
}
