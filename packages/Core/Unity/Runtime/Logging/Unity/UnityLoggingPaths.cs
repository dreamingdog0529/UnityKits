using System.IO;
using UnityEngine;

namespace UnityKits.Logging
{
    /// <summary>
    /// Unity 実行環境における既定のログ出力パスを提供します。
    /// </summary>
    public static class UnityLoggingPaths
    {
        /// <summary>
        /// 既定のログ出力サブディレクトリ名（<c>"Logs"</c>）です。
        /// </summary>
        public const string DefaultLogDirectoryName = "Logs";

        /// <summary>
        /// Unity の永続データディレクトリ配下の既定ログ出力ディレクトリパスを取得します。
        /// </summary>
        public static string DefaultLogDirectory =>
            Path.Combine(Application.persistentDataPath, DefaultLogDirectoryName);
    }
}
