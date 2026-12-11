using System;
using System.Collections.Generic;

namespace UnityKits.Input
{
    public sealed class InputHint : IEquatable<InputHint>
    {
        public static InputHint Unbound { get; } =
            new(
                isBound: false,
                kind: InputHintKind.Unbound,
                deviceFamily: InputDeviceFamily.Unknown,
                controlScheme: string.Empty,
                displayText: string.Empty,
                parts: Array.Empty<InputHintPart>()
            );

        private readonly InputHintPart[] _parts;

        public InputHint(
            bool isBound,
            InputHintKind kind,
            InputDeviceFamily deviceFamily,
            string controlScheme,
            string displayText,
            IReadOnlyList<InputHintPart> parts
        )
        {
            if (controlScheme is null)
                throw new ArgumentNullException(nameof(controlScheme));
            if (displayText is null)
                throw new ArgumentNullException(nameof(displayText));
            if (parts is null)
                throw new ArgumentNullException(nameof(parts));

            IsBound = isBound;
            Kind = kind;
            DeviceFamily = deviceFamily;
            ControlScheme = controlScheme;
            DisplayText = displayText;

            if (parts.Count == 0)
            {
                _parts = Array.Empty<InputHintPart>();
            }
            else
            {
                _parts = new InputHintPart[parts.Count];
                for (var i = 0; i < parts.Count; i++)
                {
                    _parts[i] = parts[i];
                }
            }
        }

        public bool IsBound { get; }

        public InputHintKind Kind { get; }

        public InputDeviceFamily DeviceFamily { get; }

        public string ControlScheme { get; }

        public string DisplayText { get; }

        public IReadOnlyList<InputHintPart> Parts => _parts;

        public bool Equals(InputHint? other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            if (
                IsBound != other.IsBound
                || Kind != other.Kind
                || DeviceFamily != other.DeviceFamily
                || !string.Equals(ControlScheme, other.ControlScheme, StringComparison.Ordinal)
                || !string.Equals(DisplayText, other.DisplayText, StringComparison.Ordinal)
                || _parts.Length != other._parts.Length
            )
            {
                return false;
            }

            for (var i = 0; i < _parts.Length; i++)
            {
                if (!_parts[i].Equals(other._parts[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is InputHint other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(IsBound);
            hash.Add(Kind);
            hash.Add(DeviceFamily);
            hash.Add(ControlScheme, StringComparer.Ordinal);
            hash.Add(DisplayText, StringComparer.Ordinal);
            for (var i = 0; i < _parts.Length; i++)
            {
                hash.Add(_parts[i]);
            }

            return hash.ToHashCode();
        }

        public static bool operator ==(InputHint? left, InputHint? right) => Equals(left, right);

        public static bool operator !=(InputHint? left, InputHint? right) => !Equals(left, right);
    }
}
