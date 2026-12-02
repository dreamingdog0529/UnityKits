using System;

namespace UnityKits.Assets
{
    public readonly struct AssetPath : IEquatable<AssetPath>
    {
        private readonly string? _value;

        public AssetPath(string path)
        {
            _value = Normalize(path);
        }

        public string Value => _value ?? string.Empty;

        public bool IsEmpty => _value == null;

        public string Directory
        {
            get
            {
                string value = Value;
                int index = value.LastIndexOf('/');
                return index >= 0 ? value.Substring(0, index) : string.Empty;
            }
        }

        public string FileName
        {
            get
            {
                string value = Value;
                int index = value.LastIndexOf('/');
                return index >= 0 ? value.Substring(index + 1) : value;
            }
        }

        public string Extension
        {
            get
            {
                string fileName = FileName;
                int index = fileName.LastIndexOf('.');
                return index > 0 ? fileName.Substring(index) : string.Empty;
            }
        }

        public string FileNameWithoutExtension
        {
            get
            {
                string fileName = FileName;
                string extension = Extension;
                return extension.Length == 0 ? fileName : fileName.Substring(0, fileName.Length - extension.Length);
            }
        }

        public AssetPath Combine(string relativePath)
        {
            ThrowIfNullOrEmpty(relativePath, nameof(relativePath));

            if (IsEmpty)
            {
                throw new InvalidOperationException("Cannot combine into an empty AssetPath.");
            }

            return new AssetPath(Value + "/" + relativePath.Replace('\\', '/'));
        }

        public override string ToString()
        {
            return Value;
        }

        public bool Equals(AssetPath other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetPath other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public static bool operator ==(AssetPath left, AssetPath right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AssetPath left, AssetPath right)
        {
            return !left.Equals(right);
        }

        public static implicit operator string(AssetPath path)
        {
            return path.Value;
        }

        private static string Normalize(string path)
        {
            ThrowIfNullOrEmpty(path, nameof(path));

            string[] segments = path.Replace('\\', '/').Split('/');
            if (segments.Length < 2)
            {
                throw new ArgumentException("Asset path must contain a root and at least one more segment.", nameof(path));
            }

            if (segments[0] != "Assets" && segments[0] != "Packages")
            {
                throw new ArgumentException("Asset path must start with 'Assets/' or 'Packages/'.", nameof(path));
            }

            foreach (string segment in segments)
            {
                if (segment.Length == 0 || segment == "." || segment == "..")
                {
                    throw new ArgumentException("Asset path must not contain empty, '.' or '..' segments.", nameof(path));
                }
            }

            return string.Join("/", segments);
        }

        private static void ThrowIfNullOrEmpty(string? value, string paramName)
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Value must not be empty.", paramName);
            }
        }
    }
}
