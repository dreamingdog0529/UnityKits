using System;

namespace UnityKits.Navigation
{
    public readonly struct SceneLoadOptions : IEquatable<SceneLoadOptions>
    {
        public ScenePhysicsMode PhysicsMode { get; init; }

        public int? Priority { get; init; }

        internal bool HasExplicitPhysicsMode { get; init; }

        public SceneLoadOptions WithPhysicsMode(ScenePhysicsMode physicsMode) =>
            new()
            {
                PhysicsMode = physicsMode,
                Priority = Priority,
                HasExplicitPhysicsMode = true,
            };

        public SceneLoadOptions WithPriority(int? priority) =>
            new()
            {
                PhysicsMode = PhysicsMode,
                Priority = priority,
                HasExplicitPhysicsMode = HasExplicitPhysicsMode,
            };

        public bool Equals(SceneLoadOptions other) => PhysicsMode == other.PhysicsMode && Priority == other.Priority;

        public override bool Equals(object? obj) => obj is SceneLoadOptions other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PhysicsMode, Priority);

        public static bool operator ==(SceneLoadOptions left, SceneLoadOptions right) => left.Equals(right);

        public static bool operator !=(SceneLoadOptions left, SceneLoadOptions right) => !left.Equals(right);
    }
}
