using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace UnityKits.Logging
{
    // ZLogger のローリングファイルには保持総量の上限設定がないため、ここで古いファイルから間引く
    internal static class LogFileRetention
    {
        internal const string DefaultFileNamePrefix = "app";

        private const string LogExtension = ".log";

        private static readonly char[] _invalidFileNameChars = Path.GetInvalidFileNameChars();
        private static readonly char[] _crossPlatformForbiddenChars =
        {
            '/',
            '\\',
            '*',
            '?',
            '.',
            ':',
            '<',
            '>',
            '"',
            '|',
        };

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

            if (char.IsWhiteSpace(fileNamePrefix[0]) || char.IsWhiteSpace(fileNamePrefix[fileNamePrefix.Length - 1]))
            {
                throw new ArgumentException("File name prefix must not start or end with white space.", paramName);
            }

            if (
                fileNamePrefix.IndexOfAny(_invalidFileNameChars) >= 0
                || fileNamePrefix.IndexOfAny(_crossPlatformForbiddenChars) >= 0
            )
            {
                throw new ArgumentException("File name prefix contains invalid file name characters.", paramName);
            }

            for (var i = 0; i < fileNamePrefix.Length; i++)
            {
                if (char.IsControl(fileNamePrefix[i]))
                {
                    throw new ArgumentException("File name prefix must not contain control characters.", paramName);
                }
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
                var directoryInfo = new DirectoryInfo(fullDirectoryPath);
                if (!directoryInfo.Exists)
                {
                    return;
                }

                if ((directoryInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return;
                }

                var pathComparison =
                    Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

                var rootPath = Path.GetPathRoot(fullDirectoryPath);
                if (
                    !string.IsNullOrEmpty(rootPath)
                    && string.Equals(
                        fullDirectoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        pathComparison
                    )
                )
                {
                    return;
                }

                var directoryPrefix =
                    fullDirectoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                var pattern = $"{fileNamePrefix}-*.log";
                var files = directoryInfo.GetFiles(pattern);
                var entries = new List<LogFileEntry>(files.Length);
                var totalBytes = 0L;

                for (var i = 0; i < files.Length; i++)
                {
                    var file = files[i];
                    var name = file.Name;
                    if (
                        !TryParseLogFileName(
                            name,
                            fileNamePrefix,
                            pathComparison,
                            out var datePart,
                            out var sequenceNumber
                        )
                    )
                    {
                        continue;
                    }

                    try
                    {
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
                        var lastWriteTimeUtc = file.LastWriteTimeUtc;
                        entries.Add(new LogFileEntry(file, lastWriteTimeUtc, datePart, sequenceNumber, name, length));
                        totalBytes += length;
                    }
                    catch (IOException)
                    {
                        // 並行削除などで参照できなくなったファイルはスキップして残りを処理する
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // 権限不足で参照できないファイルはスキップして残りを処理する
                    }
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

        private static bool TryParseLogFileName(
            string fileName,
            string fileNamePrefix,
            StringComparison pathComparison,
            out string datePart,
            out long sequenceNumber
        )
        {
            datePart = string.Empty;
            sequenceNumber = 0;

            var prefixWithDashLength = fileNamePrefix.Length + 1;
            var minLength = prefixWithDashLength + 4 + 1 + 1 + LogExtension.Length;
            if (fileName.Length < minLength)
            {
                return false;
            }

            if (
                !fileName.StartsWith(fileNamePrefix, pathComparison)
                || fileName[fileNamePrefix.Length] != '-'
                || !fileName.EndsWith(LogExtension, pathComparison)
            )
            {
                return false;
            }

            var bodyLength = fileName.Length - prefixWithDashLength - LogExtension.Length;
            var body = fileName.Substring(prefixWithDashLength, bodyLength);
            var separatorIndex = body.LastIndexOf('_');
            if (separatorIndex <= 0 || separatorIndex >= body.Length - 1)
            {
                return false;
            }

            var candidateDatePart = body.Substring(0, separatorIndex);
            var sequencePart = body.Substring(separatorIndex + 1);
            if (!IsValidDatePart(candidateDatePart) || !IsAsciiDigits(sequencePart))
            {
                return false;
            }

            if (!long.TryParse(sequencePart, NumberStyles.None, CultureInfo.InvariantCulture, out sequenceNumber))
            {
                return false;
            }

            datePart = candidateDatePart;
            return true;
        }

        private static bool IsValidDatePart(string value)
        {
            return value.Length switch
            {
                // yyyy
                4 => IsAsciiDigits(value, 0, 4),
                // yyyy-MM
                7 => IsAsciiDigits(value, 0, 4) && value[4] == '-' && IsAsciiDigits(value, 5, 2),
                // yyyy-MM-dd
                10 => IsAsciiDigits(value, 0, 4)
                    && value[4] == '-'
                    && IsAsciiDigits(value, 5, 2)
                    && value[7] == '-'
                    && IsAsciiDigits(value, 8, 2),
                // yyyy-MM-dd_HH
                13 => IsAsciiDigits(value, 0, 4)
                    && value[4] == '-'
                    && IsAsciiDigits(value, 5, 2)
                    && value[7] == '-'
                    && IsAsciiDigits(value, 8, 2)
                    && value[10] == '_'
                    && IsAsciiDigits(value, 11, 2),
                _ => false,
            };
        }

        private static bool IsAsciiDigits(string value) => IsAsciiDigits(value, 0, value.Length);

        private static bool IsAsciiDigits(string value, int start, int length)
        {
            if (length <= 0 || start + length > value.Length)
            {
                return false;
            }

            for (var i = 0; i < length; i++)
            {
                var ch = value[start + i];
                if (ch < '0' || ch > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static int CompareLogFiles(LogFileEntry a, LogFileEntry b)
        {
            var timeCompare = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
            if (timeCompare != 0)
            {
                return timeCompare;
            }

            var dateCompare = StringComparer.Ordinal.Compare(a.DatePart, b.DatePart);
            if (dateCompare != 0)
            {
                return dateCompare;
            }

            var sequenceCompare = a.SequenceNumber.CompareTo(b.SequenceNumber);
            return sequenceCompare != 0 ? sequenceCompare : StringComparer.Ordinal.Compare(a.Name, b.Name);
        }

        private readonly struct LogFileEntry
        {
            public readonly FileInfo File;
            public readonly DateTime LastWriteTimeUtc;
            public readonly string DatePart;
            public readonly long SequenceNumber;
            public readonly string Name;
            public readonly long Length;

            public LogFileEntry(
                FileInfo file,
                DateTime lastWriteTimeUtc,
                string datePart,
                long sequenceNumber,
                string name,
                long length
            )
            {
                File = file;
                LastWriteTimeUtc = lastWriteTimeUtc;
                DatePart = datePart;
                SequenceNumber = sequenceNumber;
                Name = name;
                Length = length;
            }
        }
    }
}
