using System;

namespace Foundation.Assets
{
    /// <summary>
    /// Unity のアセットパス（<c>Assets/</c> または <c>Packages/</c> から始まる、
    /// スラッシュ区切りの相対パス）の値オブジェクト。
    /// 生成時に正規化と検証をするので、保持している値は常に正しい形になる。
    /// </summary>
    public readonly struct AssetPath : IEquatable<AssetPath>
    {
        private readonly string? _value;

        public AssetPath(string path)
        {
            _value = Normalize(path);
        }

        /// <summary>正規化済みのパス文字列。default では空文字列。</summary>
        public string Value => _value ?? string.Empty;

        /// <summary>default(AssetPath) かどうか。</summary>
        public bool IsEmpty => _value == null;

        /// <summary>親フォルダのパス（例: <c>Assets/Art/Icons</c> の親は <c>Assets/Art</c>）。</summary>
        public string Directory
        {
            get
            {
                string value = Value;
                int index = value.LastIndexOf('/');
                return index >= 0 ? value.Substring(0, index) : string.Empty;
            }
        }

        /// <summary>末尾のファイル名（例: <c>Assets/Art/Icon.png</c> なら <c>Icon.png</c>）。</summary>
        public string FileName
        {
            get
            {
                string value = Value;
                int index = value.LastIndexOf('/');
                return index >= 0 ? value.Substring(index + 1) : value;
            }
        }

        /// <summary>拡張子（ドットを含む。無ければ空文字列）。</summary>
        public string Extension
        {
            get
            {
                string fileName = FileName;
                int index = fileName.LastIndexOf('.');
                return index > 0 ? fileName.Substring(index) : string.Empty;
            }
        }

        /// <summary>拡張子を除いたファイル名。</summary>
        public string FileNameWithoutExtension
        {
            get
            {
                string fileName = FileName;
                string extension = Extension;
                return extension.Length == 0
                    ? fileName
                    : fileName.Substring(0, fileName.Length - extension.Length);
            }
        }

        /// <summary>
        /// 相対パスを後ろに足した新しいパスを返す。
        /// 相対パス側にも同じ検証がかかる（<c>..</c> や空の区切りは不可）。
        /// </summary>
        public AssetPath Combine(string relativePath)
        {
            Throw.IfArgumentNullOrEmpty(relativePath);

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
            Throw.IfArgumentNullOrEmpty(path);

            string[] segments = path.Replace('\\', '/').Split('/');
            if (segments.Length < 2)
            {
                throw new ArgumentException(
                    "Asset path must contain a root and at least one more segment.",
                    nameof(path)
                );
            }

            if (segments[0] != "Assets" && segments[0] != "Packages")
            {
                throw new ArgumentException(
                    "Asset path must start with 'Assets/' or 'Packages/'.",
                    nameof(path)
                );
            }

            foreach (string segment in segments)
            {
                if (segment.Length == 0 || segment == "." || segment == "..")
                {
                    throw new ArgumentException(
                        "Asset path must not contain empty, '.' or '..' segments.",
                        nameof(path)
                    );
                }
            }

            return string.Join("/", segments);
        }
    }
}
