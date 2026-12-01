#nullable enable
using System;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    /// <summary>バインディングの競合先。どのアクションのどのバインディングと、どのパスで競合したか</summary>
    public readonly struct InputBindingConflict : IEquatable<InputBindingConflict>
    {
        public InputBindingConflict(InputAction action, int bindingIndex, string path)
        {
            Action = action;
            BindingIndex = bindingIndex;
            Path = path;
        }

        public InputAction Action { get; }

        public int BindingIndex { get; }

        public string Path { get; }

        public bool Equals(InputBindingConflict other)
        {
            return Equals(Action, other.Action) && BindingIndex == other.BindingIndex && Path == other.Path;
        }

        public override bool Equals(object? obj)
        {
            return obj is InputBindingConflict other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Action, BindingIndex, Path);
        }

        public static bool operator ==(InputBindingConflict left, InputBindingConflict right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(InputBindingConflict left, InputBindingConflict right)
        {
            return !left.Equals(right);
        }
    }
}
