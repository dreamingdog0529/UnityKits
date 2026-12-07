using System;

namespace UnityKits.Navigation
{
    public readonly struct SceneLoadRequest : IEquatable<SceneLoadRequest>
    {
        public SceneLoadRequest(SceneLoadOptions options, object? argument = null, Type? argumentType = null)
        {
            Options = options;
            Argument = argument;
            ArgumentType = argumentType ?? argument?.GetType();
        }

        public SceneLoadOptions Options { get; }

        public object? Argument { get; }

        public Type? ArgumentType { get; }

        public bool HasArgument => Argument is not null;

        public bool Equals(SceneLoadRequest other) =>
            Options.Equals(other.Options)
            && ReferenceEquals(Argument, other.Argument)
            && ArgumentType == other.ArgumentType;

        public override bool Equals(object? obj) => obj is SceneLoadRequest other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Options, Argument, ArgumentType);

        public static bool operator ==(SceneLoadRequest left, SceneLoadRequest right) => left.Equals(right);

        public static bool operator !=(SceneLoadRequest left, SceneLoadRequest right) => !left.Equals(right);
    }
}
