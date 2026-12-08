using System;

namespace UnityKits.Navigation
{
    public readonly struct SceneLoadRequest : IEquatable<SceneLoadRequest>
    {
        public SceneLoadRequest(SceneLoadOptions options, object? argument = null, Type? argumentType = null)
        {
            if (argument is null && argumentType is not null)
            {
                throw new ArgumentException("Cannot specify argumentType when argument is null.", nameof(argumentType));
            }

            if (argument is not null && argumentType is not null && !argumentType.IsInstanceOfType(argument))
            {
                throw new ArgumentException(
                    $"Argument of type '{argument.GetType().FullName}' is not assignable to '{argumentType.FullName}'.",
                    nameof(argument)
                );
            }

            Options = options;
            Argument = argument;
            ArgumentType = argumentType ?? argument?.GetType();
        }

        public SceneLoadOptions Options { get; }

        public object? Argument { get; }

        public Type? ArgumentType { get; }

        public bool HasArgument => Argument is not null;

        public bool Equals(SceneLoadRequest other) =>
            Options.Equals(other.Options) && Equals(Argument, other.Argument) && ArgumentType == other.ArgumentType;

        public override bool Equals(object? obj) => obj is SceneLoadRequest other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Options, Argument, ArgumentType);

        public static bool operator ==(SceneLoadRequest left, SceneLoadRequest right) => left.Equals(right);

        public static bool operator !=(SceneLoadRequest left, SceneLoadRequest right) => !left.Equals(right);
    }
}
