using System;
using System.IO;

namespace SceneScope
{
    /// <summary>
    /// シーン定数の出力先を検証します。生成したコードはコンパイル対象になる必要が
    /// あるので、許可するのはプロジェクトの Assets フォルダーの中だけです。
    /// 設定ミスでプロジェクトの外へ書き込むことを防ぎます。
    /// </summary>
    internal static class SceneConstantsOutputPath
    {
        public static bool TryResolveFolder(
            string projectRoot,
            string outputFolder,
            out string relativeFolder,
            out string error
        )
        {
            relativeFolder = null;
            error = null;

            if (string.IsNullOrWhiteSpace(outputFolder))
            {
                error = "出力フォルダーが指定されていません。";
                return false;
            }

            var assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"));
            var fullPath = Path.GetFullPath(Path.Combine(projectRoot, outputFolder.Trim()));
            if (
                !string.Equals(fullPath, assetsRoot, StringComparison.Ordinal)
                && !fullPath.StartsWith(
                    assetsRoot + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal
                )
            )
            {
                error =
                    $"出力フォルダーはプロジェクトの Assets フォルダーの中を指定してください: '{outputFolder}'";
                return false;
            }

            var relative = fullPath
                .Substring(assetsRoot.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            relativeFolder =
                relative.Length == 0
                    ? "Assets"
                    : "Assets/" + relative.Replace(Path.DirectorySeparatorChar, '/');
            return true;
        }

        public static bool IsPathUnderAssets(string projectRoot, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            var assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"));
            var fullPath = Path.GetFullPath(Path.Combine(projectRoot, path));
            return fullPath.StartsWith(
                assetsRoot + Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            );
        }
    }
}
