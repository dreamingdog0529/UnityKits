using System;
using System.Collections.Generic;
using System.IO;

namespace UnityKits.Logging
{
    // ZLogger のローリングファイルには保持総量の上限設定がないため、ここで古いファイルから間引く
    internal static class LogFileRetention
    {
        internal const string DefaultFileNamePrefix = "app";

        private static readonly char[] _invalidFileNameChars = Path.GetInvalidFileNameChars();

        internal static void ValidateFileNamePrefix(string? fileNamePrefix, string paramName)
        {
            if (fileNamePrefix is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (string.IsNullOrWhiteSpace(fileNamePrefix))
            {
                throw new ArgumentException("File name prefix must not be empty or white space.", paramName);
            }

            if (
                fileNamePrefix.IndexOfAny(_invalidFileNameChars) >= 0
                || fileNamePrefix.IndexOf('/') >= 0
                || fileNamePrefix.IndexOf('\\') >= 0
                || fileNamePrefix.IndexOf('*') >= 0
                || fileNamePrefix.IndexOf('?') >= 0
                || fileNamePrefix.IndexOf('.') >= 0
            )
            {
                throw new ArgumentException("File name prefix contains invalid file name characters.", paramName);
            }
        }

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

            if (string.IsNullOrWhiteSpace(logDirectory))
            {
                throw new ArgumentException("Log directory must not be empty or white space.", nameof(logDirectory));
            }

            ValidateFileNamePrefix(fileNamePrefix, nameof(fileNamePrefix));

            try
            {
                var fullDirectoryPath = Path.GetFullPath(logDirectory);
                if (!Directory.Exists(fullDirectoryPath))
                {
                    return;
                }

                var directoryPrefix =
                    fullDirectoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                var pathComparison =
                    Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

                var pattern = $"{fileNamePrefix}-*.log";
                var files = new DirectoryInfo(fullDirectoryPath).GetFiles(pattern);
                var entries = new List<LogFileEntry>(files.Length);
                var totalBytes = 0L;

                for (var i = 0; i < files.Length; i++)
                {
                    var file = files[i];
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    var fullFilePath = Path.GetFullPath(file.FullName);
                    if (!fullFilePath.StartsWith(directoryPrefix, pathComparison))
                    {
                        continue;
                    }

                    var length = file.Length;
                    entries.Add(new LogFileEntry(file, file.LastWriteTimeUtc, file.Name, length));
                    totalBytes += length;
                }

                if (entries.Count <= 1 || totalBytes <= maxTotalBytes)
                {
                    return;
                }

                entries.Sort(CompareLogFiles);

                // 最新のファイルは書き込み中の可能性があるため、削除対象にしない
                for (var i = 0; i < entries.Count - 1 && totalBytes > maxTotalBytes; i++)
                {
                    var entry = entries[i];
                    try
                    {
                        entry.File.Delete();
                        totalBytes -= entry.Length;
                    }
                    catch (IOException)
                    {
                        // 使用中などで削除できないファイルはスキップして次へ進む
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // 権限不足で削除できないファイルはスキップして次へ進む
                    }
                }
            }
            catch (IOException)
            {
                // 保持量の調整に失敗しても、ログ出力自体は止めない
            }
            catch (UnauthorizedAccessException)
            {
                // 保持量の調整に失敗しても、ログ出力自体は止めない
            }
        }

        private static int CompareLogFiles(LogFileEntry a, LogFileEntry b)
        {
            var timeCompare = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
            return timeCompare != 0 ? timeCompare : StringComparer.Ordinal.Compare(a.Name, b.Name);
        }

        private readonly struct LogFileEntry
        {
            public readonly FileInfo File;
            public readonly DateTime LastWriteTimeUtc;
            public readonly string Name;
            public readonly long Length;

            public LogFileEntry(FileInfo file, DateTime lastWriteTimeUtc, string name, long length)
            {
                File = file;
                LastWriteTimeUtc = lastWriteTimeUtc;
                Name = name;
                Length = length;
            }
        }
    }
}
