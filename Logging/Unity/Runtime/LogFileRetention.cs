using System;
using System.IO;

namespace UnityKits.Logging
{
    // ZLogger のローリングファイルには保持総量の上限設定がないため、ここで古いファイルから間引く
    internal static class LogFileRetention
    {
        internal const string DefaultFileNamePrefix = "app";

        internal static void Prune(
            string logDirectory,
            long maxTotalBytes,
            string fileNamePrefix = DefaultFileNamePrefix
        )
        {
            if (logDirectory is null)
            {
                throw new ArgumentNullException(nameof(logDirectory));
            }

            if (string.IsNullOrWhiteSpace(fileNamePrefix))
            {
                throw new ArgumentException(
                    "File name prefix must not be empty or white space.",
                    nameof(fileNamePrefix)
                );
            }

            try
            {
                var pattern = $"{fileNamePrefix}-*.log";
                var files = new DirectoryInfo(logDirectory).GetFiles(pattern);
                Array.Sort(files, CompareLogFiles);

                var totalBytes = 0L;
                for (var i = 0; i < files.Length; i++)
                {
                    totalBytes += files[i].Length;
                }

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

        private static int CompareLogFiles(FileInfo a, FileInfo b)
        {
            var timeCompare = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
            return timeCompare != 0 ? timeCompare : StringComparer.Ordinal.Compare(a.Name, b.Name);
        }
    }
}
