using System.IO;
using Godot;

namespace UnityKits.Logging
{
    /// <summary>Godot 環境のログ出力先パス定義</summary>
    public static class GodotLoggingPaths
    {
        /// <summary>ユーザーデータ配下の既定ログディレクトリ名</summary>
        public const string DefaultLogDirectoryName = "Logs";

        /// <summary><see cref="OS.GetUserDataDir"/> 配下の既定ログ出力ディレクトリ</summary>
        public static string DefaultLogDirectory => Path.Combine(OS.GetUserDataDir(), DefaultLogDirectoryName);
    }
}
