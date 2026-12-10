using System;
using System.IO;
using Godot;

namespace UnityKits.Navigation.Godot
{
    /// <summary>
    /// Godot の <see cref="global::Godot.PackedScene"/> リソースパスまたはインスタンスを表す <see cref="SceneSource"/> 実装です。
    /// </summary>
    public sealed class PackedSceneSource : SceneSource, IEquatable<PackedSceneSource>
    {
        /// <summary>
        /// リソースパス（例: <c>res://Scenes/Title.tscn</c>）を指定してシーンソースを生成します。
        /// </summary>
        /// <param name="scenePath">ロード対象の Godot リソースパス。</param>
        /// <param name="name">識別名。省略時はパスから拡張子を除いたファイル名を使用します。</param>
        public PackedSceneSource(string scenePath, string? name = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(scenePath);

            ScenePath = scenePath;
            PackedScene = null;
            Name = ResolveName(name, scenePath);
        }

        /// <summary>
        /// ロード済みの <see cref="global::Godot.PackedScene"/> インスタンスを指定してシーンソースを生成します。
        /// </summary>
        /// <param name="packedScene">インスタンス化対象の <see cref="global::Godot.PackedScene"/>。</param>
        /// <param name="name">識別名。省略時はリソースパス由来の名前または既定名を使用します。</param>
        public PackedSceneSource(PackedScene packedScene, string? name = null)
        {
            ArgumentNullException.ThrowIfNull(packedScene);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(packedScene), packedScene);

            PackedScene = packedScene;
            ScenePath = string.IsNullOrWhiteSpace(packedScene.ResourcePath) ? null : packedScene.ResourcePath;
            Name = ResolveName(name, ScenePath);
        }

        /// <summary>
        /// リソースパスを取得します。インスタンス直接指定でパス未設定の場合は <see langword="null"/> です。
        /// </summary>
        public string? ScenePath { get; }

        /// <summary>
        /// 直接指定された <see cref="global::Godot.PackedScene"/> を取得します。パス指定の場合は <see langword="null"/> です。
        /// </summary>
        public PackedScene? PackedScene { get; }

        /// <inheritdoc />
        public override string Name { get; }

        /// <inheritdoc />
        /// <remarks>
        /// リソースパス指定同士はパス文字列の完全一致、インスタンス指定を含む場合は <see cref="PackedScene"/> の参照一致で比較します。
        /// </remarks>
        public bool Equals(PackedSceneSource? other)
        {
            if (other is null)
            {
                return false;
            }

            if (PackedScene is not null || other.PackedScene is not null)
            {
                return ReferenceEquals(PackedScene, other.PackedScene);
            }

            return string.Equals(ScenePath, other.ScenePath, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is PackedSceneSource other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            if (PackedScene is not null)
            {
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(PackedScene);
            }

            return ScenePath is not null ? StringComparer.Ordinal.GetHashCode(ScenePath) : 0;
        }

        /// <inheritdoc />
        public override string ToString() =>
            ScenePath is not null ? $"PackedScene({ScenePath})" : $"PackedScene({Name})";

        private static string ResolveName(string? explicitName, string? scenePath)
        {
            if (!string.IsNullOrWhiteSpace(explicitName))
            {
                return explicitName;
            }

            if (!string.IsNullOrWhiteSpace(scenePath))
            {
                var fileName = Path.GetFileNameWithoutExtension(scenePath);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    return fileName;
                }

                return scenePath;
            }

            return nameof(PackedScene);
        }
    }
}
