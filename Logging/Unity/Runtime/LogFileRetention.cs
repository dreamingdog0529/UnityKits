using System;
using System.IO;
using System.Linq;

namespace UnityKits.Logging
{
    // ZLogger のローリングファイルには保持量の設定がないため、保持量はここで守る
    internal static class LogFileRetention
    {
        private const string LogFileSearchPattern = "app-*.log";

        internal static void Prune(string logDirectory, long maxTotalBytes)
        {
            if (logDirectory is null)
                throw new ArgumentNullException(nameof(logDirectory));
            try
            {
                var files = new DirectoryInfo(logDirectory).GetFiles(LogFileSearchPattern).OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal).ToArray();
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
