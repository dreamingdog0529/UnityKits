#nullable enable
using System;
using System.IO;
using System.Linq;

namespace UnityKits.Logging
{
    /// <summary>
    /// ローリングファイルログの総保持量を上限以内に保つ。
    /// ZLogger のローリングファイルには保持量の設定がないため、古いファイルから削除して上限を守る。
    /// </summary>
    public static class LogFileRetention
    {
        /// <summary>保持するログファイル総量の上限（バイト）。1ファイル1MBのローリングで約32ファイル分</summary>
        public const long MaxTotalBytes = 32L * 1024 * 1024;

        /// <summary>フォルダ内のログファイル総量が上限を超えていたら、古いものから削除する。入出力の失敗では例外を投げない</summary>
        public static void Prune(string logDirectory) => Prune(logDirectory, MaxTotalBytes);

        internal static void Prune(string logDirectory, long maxTotalBytes)
        {
            if (logDirectory is null)
                throw new ArgumentNullException(nameof(logDirectory));
            try
            {
                var files = new DirectoryInfo(logDirectory).GetFiles("app-*.log").OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal).ToArray();
                var totalBytes = files.Sum(file => file.Length);
                // 最新のファイルは書き込み中の可能性があるため、削除対象にしない
                for (var i = 0; i < files.Length - 1 && totalBytes > maxTotalBytes; i++)
                {
                    totalBytes -= files[i].Length;
                    files[i].Delete();
                }
            }
            catch (Exception)
            {
                // 保持量の調整に失敗しても、ログ出力自体は止めない
            }
        }
    }
}
