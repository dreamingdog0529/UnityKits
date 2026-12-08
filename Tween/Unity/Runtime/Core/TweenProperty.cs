using System;
using System.Collections.Generic;

namespace UnityKits.Tween
{
    public readonly struct TweenProperty : IEquatable<TweenProperty>
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, int> _nameToId = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<string> _idToName = new List<string> { string.Empty };

        public static readonly TweenProperty None;
        public static readonly TweenProperty Position = Create("Position");
        public static readonly TweenProperty PositionX = Create("PositionX");
        public static readonly TweenProperty PositionY = Create("PositionY");
        public static readonly TweenProperty PositionZ = Create("PositionZ");
        public static readonly TweenProperty LocalPosition = Create("LocalPosition");
        public static readonly TweenProperty LocalPositionX = Create("LocalPositionX");
        public static readonly TweenProperty LocalPositionY = Create("LocalPositionY");
        public static readonly TweenProperty LocalPositionZ = Create("LocalPositionZ");
        public static readonly TweenProperty Rotation = Create("Rotation");
        public static readonly TweenProperty LocalRotation = Create("LocalRotation");
        public static readonly TweenProperty LocalEulerAngles = Create("LocalEulerAngles");
        public static readonly TweenProperty LocalScale = Create("LocalScale");
        public static readonly TweenProperty LocalScaleX = Create("LocalScaleX");
        public static readonly TweenProperty LocalScaleY = Create("LocalScaleY");
        public static readonly TweenProperty LocalScaleZ = Create("LocalScaleZ");
        public static readonly TweenProperty AnchoredPosition = Create("AnchoredPosition");
        public static readonly TweenProperty AnchoredPositionX = Create("AnchoredPositionX");
        public static readonly TweenProperty AnchoredPositionY = Create("AnchoredPositionY");
        public static readonly TweenProperty SizeDelta = Create("SizeDelta");
        public static readonly TweenProperty Alpha = Create("Alpha");
        public static readonly TweenProperty Color = Create("Color");
        public static readonly TweenProperty BackgroundColor = Create("BackgroundColor");
        public static readonly TweenProperty Translate = Create("Translate");
        public static readonly TweenProperty TranslateX = Create("TranslateX");
        public static readonly TweenProperty TranslateY = Create("TranslateY");
        public static readonly TweenProperty Rotate = Create("Rotate");
        public static readonly TweenProperty Scale = Create("Scale");
        public static readonly TweenProperty Opacity = Create("Opacity");
        public static readonly TweenProperty FillAmount = Create("FillAmount");
        public static readonly TweenProperty FieldOfView = Create("FieldOfView");
        public static readonly TweenProperty OrthographicSize = Create("OrthographicSize");
        public static readonly TweenProperty Intensity = Create("Intensity");
        public static readonly TweenProperty Volume = Create("Volume");
        public static readonly TweenProperty Pitch = Create("Pitch");
        public static readonly TweenProperty MaterialProperty = Create("MaterialProperty");

        private readonly int _id;

        private TweenProperty(int id)
        {
            _id = id;
        }

        public bool IsValid => _id > 0;

        public string Name
        {
            get
            {
                lock (_sync)
                {
                    return _id > 0 && _id < _idToName.Count ? _idToName[_id] : string.Empty;
                }
            }
        }

        public static TweenProperty Create(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Property name must not be empty or whitespace.", nameof(name));
            }

            lock (_sync)
            {
                if (_nameToId.TryGetValue(name, out var existingId))
                {
                    return new TweenProperty(existingId);
                }

                var id = _idToName.Count;
                _idToName.Add(name);
                _nameToId[name] = id;
                return new TweenProperty(id);
            }
        }

        public bool Equals(TweenProperty other) => _id == other._id;

        public override bool Equals(object? obj) => obj is TweenProperty other && Equals(other);

        public override int GetHashCode() => _id;

        public override string ToString() => IsValid ? Name : "(None)";

        public static bool operator ==(TweenProperty left, TweenProperty right) => left._id == right._id;

        public static bool operator !=(TweenProperty left, TweenProperty right) => left._id != right._id;
    }
}
