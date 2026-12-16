using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace UnityKits.Debug.Http
{
    /// <summary>
    /// ローカルクライアントの検出用に実行中の <see cref="DebugHttpServer"/> が書き込む接続メタデータ
    /// </summary>
    public sealed class DebugConnectionInfo
    {
        /// <summary>
        /// サーバーがサポートする HTTP プロトコルバージョンの取得と設定
        /// </summary>
        public int ProtocolVersion { get; set; } = DebugConnectionFile.CurrentProtocolVersion;

        /// <summary>
        /// サーバープロセスの OS プロセス識別子の取得と設定
        /// </summary>
        public int ProcessId { get; set; }

        /// <summary>
        /// HTTP サーバーのベースループバック URL の取得と設定
        /// </summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// HTTP サーバーのリッスン TCP ポート番号の取得と設定
        /// </summary>
        public int Port { get; set; }

        /// <summary>
        /// サーバーが要求する Bearer 認証トークンの取得と設定
        /// </summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// サーバーが開始した UTC タイムスタンプの取得と設定
        /// </summary>
        public DateTimeOffset StartedAtUtc { get; set; }
    }

    /// <summary>
    /// UnityKits.Debug 接続ファイルに対する安全な読み取り・書き込み・削除とプロセス生存確認のヘルパー。
    /// 親ディレクトリと接続ファイルの所有者・権限検証は Windows、Linux（x64 / arm64）、macOS（x64 / arm64）のみサポートし、
    /// Android や iOS などの未対応環境では安全側（fail-closed）で <see cref="UnauthorizedAccessException"/> を送出する。
    /// </summary>
    public static class DebugConnectionFile
    {
        /// <summary>
        /// 現在の HTTP 接続プロトコルバージョン
        /// </summary>
        public const int CurrentProtocolVersion = 1;

        /// <summary>
        /// UnityKits.Debug 接続ファイルの既定のファイル名
        /// </summary>
        public const string DefaultFileName = "unitykits-debug.json";

        /// <summary>
        /// 接続ファイルを配置するユーザー専用サブディレクトリの既定名
        /// </summary>
        public const string DefaultDirectoryName = "unitykits-debug";

        internal const int MaxConnectionFileBytes = 64 * 1024;
        private const int LockRetryCount = 25;
        private const int LockRetryDelayMs = 20;

        private static readonly ConcurrentDictionary<string, object> _pathGates = new(StringComparer.Ordinal);

        private static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        /// <summary>
        /// 接続ファイルを安全に配置するユーザー専用ディレクトリの既定パスを返す
        /// </summary>
        public static string GetDefaultDirectoryPath()
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                return Path.Combine(baseDir, DefaultDirectoryName);
            }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                return Path.Combine(userProfile, "." + DefaultDirectoryName);
            }

            var suffix = BuildTempUserSuffix();
            return Path.Combine(Path.GetTempPath(), DefaultDirectoryName + "-" + suffix);
        }

        /// <summary>
        /// ユーザー専用ディレクトリ配下の既定の接続ファイルパスを返す
        /// </summary>
        public static string GetDefaultFilePath() => Path.Combine(GetDefaultDirectoryPath(), DefaultFileName);

        /// <summary>
        /// 指定されたファイルパスへの接続メタデータの安全なアトミック書き込み
        /// </summary>
        /// <param name="path">書き込み先のファイルパス</param>
        /// <param name="info">シリアル化する接続メタデータ</param>
        public static void Write(string path, DebugConnectionInfo info)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(info);
#else
            if (info is null)
            {
                throw new ArgumentNullException(nameof(info));
            }
#endif

            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("Connection file path must have a parent directory.", nameof(path));
            }

            var json = JsonSerializer.Serialize(info, _writeOptions);
            if (Encoding.UTF8.GetByteCount(json) > MaxConnectionFileBytes)
            {
                throw new InvalidDataException("Connection file exceeds maximum supported size.");
            }

            if (IsWindowsPlatform())
            {
                WriteWindows(fullPath, directory!, json);
            }
            else
            {
                WriteUnix(fullPath, directory!, json);
            }
        }

        /// <summary>
        /// 指定されたファイルパスからの接続メタデータの安全な読み取りと検証
        /// </summary>
        /// <param name="path">接続ファイルのパス</param>
        /// <returns>逆シリアル化された <see cref="DebugConnectionInfo"/></returns>
        public static DebugConnectionInfo Read(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("Connection file path must have a parent directory.", nameof(path));
            }

            var json = IsWindowsPlatform() ? ReadWindows(fullPath, directory!) : ReadUnix(fullPath, directory!);

            var info = JsonSerializer.Deserialize<DebugConnectionInfo>(json, DebugHttpJson.Options)
                ?? throw new InvalidDataException("Connection file deserialized to null.");

            if (info.ProtocolVersion != CurrentProtocolVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported connection file protocol version {info.ProtocolVersion}; expected {CurrentProtocolVersion}."
                );
            }

            if (string.IsNullOrWhiteSpace(info.Url) && info.Port > 0)
            {
                info.Url = "http://127.0.0.1:" + info.Port + "/";
            }

            return info;
        }

        /// <summary>
        /// 一般的な I/O エラーや形式エラーで例外をスローせずに、指定されたファイルパスから接続メタデータを読み取り検証する試行
        /// </summary>
        /// <param name="path">接続ファイルのパス</param>
        /// <param name="info">このメソッドが <see langword="true"/> を返す場合は逆シリアル化された接続情報、それ以外の場合は <see langword="null"/></param>
        /// <returns>ファイルの読み取りと解析が成功した場合は <see langword="true"/>、それ以外の場合は <see langword="false"/></returns>
        public static bool TryRead(string path, out DebugConnectionInfo? info)
        {
            try
            {
                if (!File.Exists(path))
                {
                    info = null;
                    return false;
                }

                info = Read(path);
                return true;
            }
            catch (Exception exception)
                when (exception is IOException
                    || exception is JsonException
                    || exception is InvalidDataException
                    || exception is UnauthorizedAccessException
                )
            {
                info = null;
                return false;
            }
        }

        /// <summary>
        /// 指定されたパスの接続ファイルが存在する場合の削除
        /// </summary>
        /// <param name="path">削除する接続ファイルのパス</param>
        public static void Delete(string path) => Delete(path, expectedToken: null);

        /// <summary>
        /// 指定されたパスの接続ファイルが存在し、かつ <paramref name="expectedToken"/> 指定時はトークンが一致する場合のみ削除
        /// </summary>
        /// <param name="path">削除する接続ファイルのパス</param>
        /// <param name="expectedToken">削除対象であることを確認するための期待トークン</param>
        public static void Delete(string path, string? expectedToken)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                var fullPath = Path.GetFullPath(path);
                var directory = Path.GetDirectoryName(fullPath);
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    return;
                }

                // Serialize token verification and deletion with publish operations to prevent deleting a newer generation.
                lock (GetPathGate(fullPath))
                {
                    if (IsWindowsPlatform())
                    {
                        DeleteWindowsLocked(fullPath, directory!, expectedToken);
                    }
                    else
                    {
                        DeleteUnixLocked(fullPath, directory!, expectedToken);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (JsonException) { }
            catch (InvalidDataException) { }
        }

        /// <summary>
        /// 指定された識別子のプロセスが現在実行中かどうかの判定
        /// </summary>
        /// <param name="processId">確認する OS プロセス識別子</param>
        /// <returns>プロセスが存在し終了していない場合は <see langword="true"/>、それ以外の場合は <see langword="false"/></returns>
        public static bool IsProcessAlive(int processId)
        {
            if (processId <= 0)
            {
                return false;
            }

            try
            {
                using var process = Process.GetProcessById(processId);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (Win32Exception)
            {
                return false;
            }
        }

        private static object GetPathGate(string fullPath)
        {
            var key = IsWindowsPlatform() ? fullPath.ToUpperInvariant() : fullPath;
            return _pathGates.GetOrAdd(key, static _ => new object());
        }

        private static string GetLockFilePath(string fullPath, string directory) =>
            Path.Combine(directory, "." + Path.GetFileName(fullPath) + ".lock");

        private static string BuildTempUserSuffix()
        {
            if (!IsWindowsPlatform())
            {
                try
                {
                    return UnixNative.GetEffectiveUserId().ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }

            var raw = Environment.UserName;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "user";
            }

            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }

            return sb.ToString();
        }

        private static bool IsWindowsPlatform()
        {
#if NET6_0_OR_GREATER
            return OperatingSystem.IsWindows();
#else
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
#endif
        }

        private static void EnsureSupportedUnixPlatform()
        {
#if UNITY_ANDROID || UNITY_IOS || UNITY_TVOS
            throw new UnauthorizedAccessException(
                "Connection file security verification is not supported on mobile platforms."
            );
#elif NET6_0_OR_GREATER
            if (
                OperatingSystem.IsAndroid()
                || OperatingSystem.IsIOS()
                || OperatingSystem.IsTvOS()
                || OperatingSystem.IsWatchOS()
            )
            {
                throw new UnauthorizedAccessException(
                    "Connection file security verification is not supported on mobile platforms."
                );
            }
#endif
        }

        private static void WriteUnix(string fullPath, string directory, string json)
        {
            EnsureSupportedUnixPlatform();
            EnsureUnixPrivateDirectory(directory);
            VerifyUnixDirectory(directory);

            lock (GetPathGate(fullPath))
            {
                var lockFd = AcquireUnixLock(GetLockFilePath(fullPath, directory));
                try
                {
                    VerifyUnixDirectory(directory);
                    VerifyUnixExistingTargetIfPresent(fullPath);

                    var fileName = Path.GetFileName(fullPath);
                    var tempPath = Path.Combine(
                        directory,
                        "." + fileName + "." + Guid.NewGuid().ToString("N") + ".tmp"
                    );
                    try
                    {
#if NET7_0_OR_GREATER
                        if (!OperatingSystem.IsWindows())
                        {
                            var streamOptions = new FileStreamOptions
                            {
                                Mode = FileMode.CreateNew,
                                Access = FileAccess.Write,
                                Share = FileShare.None,
                                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                            };
                            using (var writer = new StreamWriter(tempPath, Encoding.UTF8, streamOptions))
                            {
                                writer.Write(json);
                            }

                            VerifyUnixRegularFile(tempPath);
                        }
#else
                        WriteUnixTempFileLegacy(tempPath, json);
#endif

                        VerifyUnixExistingTargetIfPresent(fullPath);
                        var renameResult = UnixNative.Rename(
                            ToNullTerminatedUtf8(tempPath),
                            ToNullTerminatedUtf8(fullPath)
                        );
                        if (renameResult != 0)
                        {
                            var errno = Marshal.GetLastWin32Error();
                            throw new IOException($"Failed to atomically publish connection file (errno {errno}).");
                        }
                    }
                    catch
                    {
                        TryDeleteTempFile(tempPath);
                        throw;
                    }
                }
                finally
                {
                    ReleaseUnixLock(lockFd);
                }
            }
        }

        private static string ReadUnix(string fullPath, string directory)
        {
            EnsureSupportedUnixPlatform();
            VerifyUnixDirectory(directory);

            // O_NONBLOCK prevents opening a FIFO from blocking indefinitely before fstat verifies it is a regular file.
            var fd = UnixNative.Open(
                ToNullTerminatedUtf8(fullPath),
                UnixNative.OpenReadOnly | UnixNative.GetOpenNoFollowFlag() | UnixNative.GetOpenNonBlockFlag(),
                0
            );
            if (fd < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                if (errno == UnixNative.ErrnoNoEntry)
                {
                    throw new FileNotFoundException("Connection file not found.", fullPath);
                }

                if (errno == UnixNative.GetErrnoLoop())
                {
                    throw new UnauthorizedAccessException("Connection file must not be a symbolic link.");
                }

                throw new UnauthorizedAccessException($"Failed to open connection file securely (errno {errno}).");
            }

            try
            {
                VerifyUnixFileDescriptor(fd);
                return ReadAllUtf8FromUnixFd(fd);
            }
            finally
            {
                _ = UnixNative.Close(fd);
            }
        }

        private static void DeleteUnixLocked(string fullPath, string directory, string? expectedToken)
        {
            EnsureSupportedUnixPlatform();
            VerifyUnixDirectory(directory);

            var lockFd = AcquireUnixLock(GetLockFilePath(fullPath, directory));
            try
            {
                if (!File.Exists(fullPath))
                {
                    return;
                }

                if (expectedToken is not null)
                {
                    var json = ReadUnix(fullPath, directory);
                    var existing = JsonSerializer.Deserialize<DebugConnectionInfo>(json, DebugHttpJson.Options);
                    if (
                        existing is null
                        || existing.ProtocolVersion != CurrentProtocolVersion
                        || !string.Equals(existing.Token, expectedToken, StringComparison.Ordinal)
                    )
                    {
                        return;
                    }
                }
                else if (
                    TryUnixLStat(fullPath, out var mode, out _, out _)
                    && (mode & UnixNative.ModeTypeMask) == UnixNative.ModeSymlink
                )
                {
                    return;
                }

                File.Delete(fullPath);
            }
            finally
            {
                ReleaseUnixLock(lockFd);
            }
        }

        private static int AcquireUnixLock(string lockPath)
        {
            var flags =
                UnixNative.OpenReadWrite
                | UnixNative.GetOpenCreateFlag()
                | UnixNative.GetOpenNoFollowFlag()
                | UnixNative.GetOpenNonBlockFlag();
            var fd = UnixNative.Open(ToNullTerminatedUtf8(lockPath), flags, UnixNative.Mode0600);
            if (fd < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                if (errno == UnixNative.GetErrnoLoop())
                {
                    throw new UnauthorizedAccessException("Connection lock file must not be a symbolic link.");
                }

                throw new IOException($"Failed to open connection lock file (errno {errno}).");
            }

            try
            {
                VerifyUnixFileDescriptor(fd);
                var wouldBlock = UnixNative.GetErrnoWouldBlock();
                for (var attempt = 0; attempt < LockRetryCount; attempt++)
                {
                    if (UnixNative.Flock(fd, UnixNative.LockExclusive | UnixNative.LockNonBlocking) == 0)
                    {
                        return fd;
                    }

                    var errno = Marshal.GetLastWin32Error();
                    if (errno == UnixNative.ErrnoIntr)
                    {
                        continue;
                    }

                    if (errno == wouldBlock && attempt + 1 < LockRetryCount)
                    {
                        Thread.Sleep(LockRetryDelayMs);
                        continue;
                    }

                    throw new IOException($"Failed to acquire connection file lock (errno {errno}).");
                }

                throw new IOException("Timed out waiting for connection file lock.");
            }
            catch
            {
                _ = UnixNative.Close(fd);
                throw;
            }
        }

        private static void ReleaseUnixLock(int fd)
        {
            try
            {
                _ = UnixNative.Flock(fd, UnixNative.LockUnlock);
            }
            finally
            {
                _ = UnixNative.Close(fd);
            }
        }

        private static void EnsureUnixPrivateDirectory(string directory)
        {
            if (Directory.Exists(directory))
            {
                return;
            }

#if NET7_0_OR_GREATER
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(
                    directory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                );
            }
#else
            CreateUnixDirectoryRecursive(directory);
#endif
        }

#if !NET7_0_OR_GREATER
        private static void CreateUnixDirectoryRecursive(string directory)
        {
            var stack = new Stack<string>();
            var current = directory;
            while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
            {
                stack.Push(current);
                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                {
                    break;
                }

                current = parent;
            }

            while (stack.Count > 0)
            {
                var next = stack.Pop();
                var result = UnixNative.Mkdir(ToNullTerminatedUtf8(next), UnixNative.Mode0700);
                if (result != 0)
                {
                    var errno = Marshal.GetLastWin32Error();
                    if (errno != UnixNative.ErrnoExists)
                    {
                        throw new IOException($"Failed to create private directory '{next}' (errno {errno}).");
                    }
                }
            }
        }

        private static void WriteUnixTempFileLegacy(string tempPath, string json)
        {
            var flags =
                UnixNative.OpenWriteOnly
                | UnixNative.GetOpenCreateFlag()
                | UnixNative.GetOpenExclusiveFlag()
                | UnixNative.GetOpenNoFollowFlag();

            var fd = UnixNative.Open(ToNullTerminatedUtf8(tempPath), flags, UnixNative.Mode0600);
            if (fd < 0)
            {
                var errno = Marshal.GetLastWin32Error();
                throw new IOException($"Failed to create private temporary connection file (errno {errno}).");
            }

            try
            {
                VerifyUnixFileDescriptor(fd);
                var bytes = Encoding.UTF8.GetBytes(json);
                WriteAllToUnixFd(fd, bytes);
            }
            finally
            {
                _ = UnixNative.Close(fd);
            }
        }
#endif

        private static string ReadAllUtf8FromUnixFd(int fd)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var n = UnixNative.Read(fd, buf, (IntPtr)buf.Length).ToInt64();
                if (n < 0)
                {
                    var errno = Marshal.GetLastWin32Error();
                    if (errno == UnixNative.ErrnoIntr)
                    {
                        continue;
                    }

                    throw new IOException($"Failed to read connection file (errno {errno}).");
                }

                if (n == 0)
                {
                    break;
                }

                if (ms.Length + n > MaxConnectionFileBytes)
                {
                    throw new InvalidDataException("Connection file exceeds maximum supported size.");
                }

                ms.Write(buf, 0, (int)n);
            }

            var text = Encoding.UTF8.GetString(ms.ToArray());
            return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
        }

#if !NET7_0_OR_GREATER
        private static void WriteAllToUnixFd(int fd, byte[] bytes)
        {
            var offset = 0;
            while (offset < bytes.Length)
            {
                var remaining = bytes.Length - offset;
                var slice = offset == 0 ? bytes : new byte[remaining];
                if (offset > 0)
                {
                    Buffer.BlockCopy(bytes, offset, slice, 0, remaining);
                }

                var written = UnixNative.Write(fd, slice, (IntPtr)remaining).ToInt64();
                if (written < 0)
                {
                    var errno = Marshal.GetLastWin32Error();
                    if (errno == UnixNative.ErrnoIntr)
                    {
                        continue;
                    }

                    throw new IOException($"Failed to write connection file (errno {errno}).");
                }

                offset += (int)written;
            }
        }
#endif

        private static void VerifyUnixDirectory(string directory)
        {
            if (!TryUnixLStat(directory, out var mode, out var uid, out var errno))
            {
                if (errno == UnixNative.ErrnoNoEntry)
                {
                    throw new DirectoryNotFoundException(
                        $"Connection file parent directory '{directory}' does not exist."
                    );
                }

                throw new UnauthorizedAccessException(
                    $"Failed to inspect parent directory '{directory}' (errno {errno})."
                );
            }

            var type = mode & UnixNative.ModeTypeMask;
            if (type != UnixNative.ModeDirectory)
            {
                throw new UnauthorizedAccessException(
                    "Connection file parent directory must be a real directory, not a symbolic link."
                );
            }

            var currentUid = UnixNative.GetEffectiveUserId();
            if (uid != currentUid)
            {
                throw new UnauthorizedAccessException(
                    "Connection file parent directory must be owned by the current user."
                );
            }

            if ((mode & UnixNative.ModeGroupOtherMask) != 0)
            {
                throw new UnauthorizedAccessException(
                    "Connection file parent directory must not grant group or other permissions."
                );
            }
        }

        private static void VerifyUnixExistingTargetIfPresent(string fullPath)
        {
            if (!TryUnixLStat(fullPath, out var mode, out var uid, out var errno))
            {
                if (errno == UnixNative.ErrnoNoEntry)
                {
                    return;
                }

                throw new UnauthorizedAccessException(
                    $"Failed to inspect existing connection file '{fullPath}' (errno {errno})."
                );
            }

            ValidateUnixFileStat(mode, uid);
        }

#if NET7_0_OR_GREATER
        private static void VerifyUnixRegularFile(string filePath)
        {
            if (!TryUnixLStat(filePath, out var mode, out var uid, out var errno))
            {
                throw new UnauthorizedAccessException($"Failed to inspect temporary connection file (errno {errno}).");
            }

            ValidateUnixFileStat(mode, uid);
        }
#endif

        private static void VerifyUnixFileDescriptor(int fd)
        {
            if (!TryUnixFStat(fd, out var mode, out var uid, out var errno))
            {
                throw new UnauthorizedAccessException(
                    $"Failed to verify open connection file descriptor (errno {errno})."
                );
            }

            ValidateUnixFileStat(mode, uid);
        }

        private static void ValidateUnixFileStat(uint mode, uint uid)
        {
            var type = mode & UnixNative.ModeTypeMask;
            if (type != UnixNative.ModeRegularFile)
            {
                throw new UnauthorizedAccessException(
                    "Connection file must be a regular file, not a symbolic link or special file."
                );
            }

            var currentUid = UnixNative.GetEffectiveUserId();
            if (uid != currentUid)
            {
                throw new UnauthorizedAccessException("Connection file must be owned by the current user.");
            }

            if ((mode & UnixNative.ModeGroupOtherMask) != 0)
            {
                throw new UnauthorizedAccessException("Connection file must not grant group or other permissions.");
            }
        }

        private static bool TryUnixLStat(string path, out uint mode, out uint uid, out int errno)
        {
            var pathBytes = ToNullTerminatedUtf8(path);
            var buffer = new byte[256];
            int result;
            try
            {
                if (
                    RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    && RuntimeInformation.ProcessArchitecture == Architecture.X64
                )
                {
                    result = UnixNative.LStatInode64(pathBytes, buffer);
                }
                else
                {
                    result = UnixNative.LStat(pathBytes, buffer);
                }
            }
            catch (EntryPointNotFoundException) when (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var version = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? 1 : 0;
                result = UnixNative.LxStat(version, pathBytes, buffer);
            }
            catch (DllNotFoundException ex)
            {
                throw new UnauthorizedAccessException("Unable to verify Unix file security.", ex);
            }

            if (result != 0)
            {
                errno = Marshal.GetLastWin32Error();
                mode = 0;
                uid = 0;
                return false;
            }

            ExtractUnixStatFields(buffer, out mode, out uid);
            errno = 0;
            return true;
        }

        private static bool TryUnixFStat(int fd, out uint mode, out uint uid, out int errno)
        {
            var buffer = new byte[256];
            int result;
            try
            {
                if (
                    RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    && RuntimeInformation.ProcessArchitecture == Architecture.X64
                )
                {
                    result = UnixNative.FStatInode64(fd, buffer);
                }
                else
                {
                    result = UnixNative.FStat(fd, buffer);
                }
            }
            catch (EntryPointNotFoundException) when (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var version = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? 1 : 0;
                result = UnixNative.FxStat(version, fd, buffer);
            }
            catch (DllNotFoundException ex)
            {
                throw new UnauthorizedAccessException("Unable to verify Unix file descriptor security.", ex);
            }

            if (result != 0)
            {
                errno = Marshal.GetLastWin32Error();
                mode = 0;
                uid = 0;
                return false;
            }

            ExtractUnixStatFields(buffer, out mode, out uid);
            errno = 0;
            return true;
        }

        private static void ExtractUnixStatFields(byte[] buffer, out uint mode, out uint uid)
        {
            // Keep explicit per-ABI offsets so netstandard2.1 and Unity runtimes avoid external POSIX dependencies.
            const int linuxX64ModeOffset = 24;
            const int linuxX64UidOffset = 28;
            const int linuxArm64ModeOffset = 16;
            const int linuxArm64UidOffset = 24;
            const int osxModeOffset = 4;
            const int osxUidOffset = 16;

            EnsureSupportedUnixPlatform();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                {
                    mode = BitConverter.ToUInt32(buffer, linuxX64ModeOffset);
                    uid = BitConverter.ToUInt32(buffer, linuxX64UidOffset);
                    return;
                }

                if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                {
                    mode = BitConverter.ToUInt32(buffer, linuxArm64ModeOffset);
                    uid = BitConverter.ToUInt32(buffer, linuxArm64UidOffset);
                    return;
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                if (
                    RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                    || RuntimeInformation.ProcessArchitecture == Architecture.X64
                )
                {
                    mode = BitConverter.ToUInt16(buffer, osxModeOffset);
                    uid = BitConverter.ToUInt32(buffer, osxUidOffset);
                    return;
                }
            }

            throw new UnauthorizedAccessException(
                "Unsupported Unix platform or architecture for connection file security verification. Supported Unix targets are Linux (x64/arm64) and macOS (x64/arm64)."
            );
        }

        private static byte[] ToNullTerminatedUtf8(string value)
        {
            var byteCount = Encoding.UTF8.GetByteCount(value);
            var bytes = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(value, 0, value.Length, bytes, 0);
            bytes[byteCount] = 0;
            return bytes;
        }

        private static void WriteWindows(string fullPath, string directory, string json)
        {
            var (userSidBytes, userSidString) = GetWindowsCurrentUserSid();
            var securityDescriptor = CreateWindowsProtectedSecurityDescriptor(userSidString);

            try
            {
                var sa = new WindowsNative.SecurityAttributes
                {
                    Length = Marshal.SizeOf<WindowsNative.SecurityAttributes>(),
                    SecurityDescriptor = securityDescriptor,
                    InheritHandle = false,
                };

                EnsureWindowsPrivateDirectory(directory, ref sa);
                VerifyWindowsPathSecurity(directory, userSidBytes, expectDirectory: true);

                lock (GetPathGate(fullPath))
                {
                    using var lockHandle = AcquireWindowsLock(
                        GetLockFilePath(fullPath, directory),
                        userSidBytes,
                        ref sa
                    );

                    VerifyWindowsPathSecurity(directory, userSidBytes, expectDirectory: true);
                    VerifyWindowsExistingTargetIfPresent(fullPath, userSidBytes);

                    var fileName = Path.GetFileName(fullPath);
                    var tempPath = Path.Combine(
                        directory,
                        "." + fileName + "." + Guid.NewGuid().ToString("N") + ".tmp"
                    );
                    try
                    {
                        using (
                            var handle = WindowsNative.CreateFile(
                                tempPath,
                                WindowsNative.GenericWrite,
                                0,
                                ref sa,
                                WindowsNative.CreateNew,
                                WindowsNative.FileAttributeNormal | WindowsNative.FileFlagOpenReparsePoint,
                                IntPtr.Zero
                            )
                        )
                        {
                            if (handle.IsInvalid)
                            {
                                var error = Marshal.GetLastWin32Error();
                                throw new IOException(
                                    $"Failed to create private temporary connection file (Win32 error {error})."
                                );
                            }

                            VerifyWindowsHandleSecurity(handle, userSidBytes, expectDirectory: false);
                            using var stream = new FileStream(handle, FileAccess.Write);
                            using var writer = new StreamWriter(stream, Encoding.UTF8);
                            writer.Write(json);
                            writer.Flush();
                        }

                        VerifyWindowsExistingTargetIfPresent(fullPath, userSidBytes);

                        if (!WindowsNative.MoveFileEx(tempPath, fullPath, WindowsNative.MoveFileReplaceExisting))
                        {
                            var error = Marshal.GetLastWin32Error();
                            throw new IOException(
                                $"Failed to atomically publish connection file (Win32 error {error})."
                            );
                        }
                    }
                    catch
                    {
                        TryDeleteTempFile(tempPath);
                        throw;
                    }
                }
            }
            finally
            {
                if (securityDescriptor != IntPtr.Zero)
                {
                    _ = WindowsNative.LocalFree(securityDescriptor);
                }
            }
        }

        private static string ReadWindows(string fullPath, string directory)
        {
            var (userSidBytes, _) = GetWindowsCurrentUserSid();
            VerifyWindowsPathSecurity(directory, userSidBytes, expectDirectory: true);

            // Open once with FILE_FLAG_OPEN_REPARSE_POINT and verify the same handle before reading to prevent TOCTOU swaps.
            using var handle = WindowsNative.CreateFileNoSecurityAttributes(
                fullPath,
                WindowsNative.GenericRead,
                WindowsNative.FileShareRead,
                IntPtr.Zero,
                WindowsNative.OpenExisting,
                WindowsNative.FileAttributeNormal | WindowsNative.FileFlagOpenReparsePoint,
                IntPtr.Zero
            );
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                if (IsWindowsNotFoundError(error))
                {
                    throw new FileNotFoundException("Connection file not found.", fullPath);
                }

                if (error == WindowsNative.ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException($"Access denied while opening connection file '{fullPath}'.");
                }

                throw new IOException($"Failed to open connection file '{fullPath}' (Win32 error {error}).");
            }

            VerifyWindowsHandleSecurity(handle, userSidBytes, expectDirectory: false);
            using var stream = new FileStream(handle, FileAccess.Read);
            return ReadAllUtf8FromStream(stream);
        }

        private static void DeleteWindowsLocked(string fullPath, string directory, string? expectedToken)
        {
            var (userSidBytes, userSidString) = GetWindowsCurrentUserSid();
            VerifyWindowsPathSecurity(directory, userSidBytes, expectDirectory: true);

            var securityDescriptor = CreateWindowsProtectedSecurityDescriptor(userSidString);
            try
            {
                var sa = new WindowsNative.SecurityAttributes
                {
                    Length = Marshal.SizeOf<WindowsNative.SecurityAttributes>(),
                    SecurityDescriptor = securityDescriptor,
                    InheritHandle = false,
                };

                using var lockHandle = AcquireWindowsLock(GetLockFilePath(fullPath, directory), userSidBytes, ref sa);

                var attrs = WindowsNative.GetFileAttributes(fullPath);
                if (attrs == WindowsNative.InvalidFileAttributes)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (IsWindowsNotFoundError(error))
                    {
                        return;
                    }

                    throw new UnauthorizedAccessException(
                        $"Failed to inspect connection file '{fullPath}' before deletion (Win32 error {error})."
                    );
                }

                if (expectedToken is not null)
                {
                    var json = ReadWindows(fullPath, directory);
                    var existing = JsonSerializer.Deserialize<DebugConnectionInfo>(json, DebugHttpJson.Options);
                    if (
                        existing is null
                        || existing.ProtocolVersion != CurrentProtocolVersion
                        || !string.Equals(existing.Token, expectedToken, StringComparison.Ordinal)
                    )
                    {
                        return;
                    }
                }
                else if (((FileAttributes)attrs & FileAttributes.ReparsePoint) != 0)
                {
                    return;
                }

                File.Delete(fullPath);
            }
            finally
            {
                if (securityDescriptor != IntPtr.Zero)
                {
                    _ = WindowsNative.LocalFree(securityDescriptor);
                }
            }
        }

        private static IntPtr CreateWindowsProtectedSecurityDescriptor(string userSidString)
        {
            var sddl = $"D:P(A;;FA;;;{userSidString})";
            if (
                !WindowsNative.ConvertStringSecurityDescriptorToSecurityDescriptor(
                    sddl,
                    1,
                    out var securityDescriptor,
                    out _
                )
            )
            {
                throw new UnauthorizedAccessException(
                    "Failed to construct protected Windows DACL for connection file."
                );
            }

            return securityDescriptor;
        }

        private static SafeFileHandle AcquireWindowsLock(
            string lockPath,
            byte[] userSidBytes,
            ref WindowsNative.SecurityAttributes sa
        )
        {
            for (var attempt = 0; attempt < LockRetryCount; attempt++)
            {
                var handle = WindowsNative.CreateFile(
                    lockPath,
                    WindowsNative.GenericRead | WindowsNative.GenericWrite,
                    0,
                    ref sa,
                    WindowsNative.OpenAlways,
                    WindowsNative.FileAttributeNormal | WindowsNative.FileFlagOpenReparsePoint,
                    IntPtr.Zero
                );
                if (!handle.IsInvalid)
                {
                    try
                    {
                        VerifyWindowsHandleSecurity(handle, userSidBytes, expectDirectory: false);
                        return handle;
                    }
                    catch
                    {
                        handle.Dispose();
                        throw;
                    }
                }

                handle.Dispose();
                var error = Marshal.GetLastWin32Error();
                if (error == WindowsNative.ErrorSharingViolation && attempt + 1 < LockRetryCount)
                {
                    Thread.Sleep(LockRetryDelayMs);
                    continue;
                }

                if (error == WindowsNative.ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException(
                        $"Access denied while opening connection lock file (Win32 error {error})."
                    );
                }

                throw new IOException($"Failed to acquire connection lock file (Win32 error {error}).");
            }

            throw new IOException("Timed out waiting for connection file lock.");
        }

        private static void VerifyWindowsExistingTargetIfPresent(string fullPath, byte[] userSidBytes)
        {
            var attrs = WindowsNative.GetFileAttributes(fullPath);
            if (attrs == WindowsNative.InvalidFileAttributes)
            {
                var error = Marshal.GetLastWin32Error();
                if (IsWindowsNotFoundError(error))
                {
                    return;
                }

                if (error == WindowsNative.ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException(
                        $"Access denied while inspecting existing connection file '{fullPath}'."
                    );
                }

                throw new IOException(
                    $"Failed to inspect existing connection file '{fullPath}' (Win32 error {error})."
                );
            }

            VerifyWindowsPathSecurity(fullPath, userSidBytes, expectDirectory: false);
        }

        private static bool IsWindowsNotFoundError(int error) =>
            error == WindowsNative.ErrorFileNotFound || error == WindowsNative.ErrorPathNotFound;

        private static string ReadAllUtf8FromStream(Stream stream)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var n = stream.Read(buf, 0, buf.Length);
                if (n <= 0)
                {
                    break;
                }

                if (ms.Length + n > MaxConnectionFileBytes)
                {
                    throw new InvalidDataException("Connection file exceeds maximum supported size.");
                }

                ms.Write(buf, 0, n);
            }

            var text = Encoding.UTF8.GetString(ms.ToArray());
            return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
        }

        private static void EnsureWindowsPrivateDirectory(string directory, ref WindowsNative.SecurityAttributes sa)
        {
            if (Directory.Exists(directory))
            {
                return;
            }

            var stack = new Stack<string>();
            var current = directory;
            while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
            {
                stack.Push(current);
                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                {
                    break;
                }

                current = parent;
            }

            while (stack.Count > 0)
            {
                var next = stack.Pop();
                if (!WindowsNative.CreateDirectory(next, ref sa))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != WindowsNative.ErrorAlreadyExists)
                    {
                        throw new IOException($"Failed to create private directory '{next}' (Win32 error {error}).");
                    }
                }
            }
        }

        private static void VerifyWindowsPathSecurity(string path, byte[] expectedUserSid, bool expectDirectory)
        {
            var attrs = WindowsNative.GetFileAttributes(path);
            if (attrs == WindowsNative.InvalidFileAttributes)
            {
                var error = Marshal.GetLastWin32Error();
                if (IsWindowsNotFoundError(error))
                {
                    throw new FileNotFoundException($"Path '{path}' does not exist.", path);
                }

                if (error == WindowsNative.ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException($"Access denied while inspecting path '{path}'.");
                }

                throw new IOException($"Failed to inspect attributes for '{path}' (Win32 error {error}).");
            }

            ValidateWindowsFileAttributes((FileAttributes)attrs, expectDirectory);

            var secResult = WindowsNative.GetNamedSecurityInfo(
                path,
                WindowsNative.SeFileObject,
                WindowsNative.OwnerSecurityInformation | WindowsNative.DaclSecurityInformation,
                out var ownerSidPtr,
                out _,
                out var daclPtr,
                out _,
                out var securityDescriptor
            );
            if (secResult != 0 || securityDescriptor == IntPtr.Zero)
            {
                throw new UnauthorizedAccessException(
                    $"Failed to read Windows security descriptor (error {secResult})."
                );
            }

            VerifyWindowsSecurityDescriptor(ownerSidPtr, daclPtr, securityDescriptor, expectedUserSid);
        }

        private static void VerifyWindowsHandleSecurity(
            SafeFileHandle handle,
            byte[] expectedUserSid,
            bool expectDirectory
        )
        {
            var fileType = WindowsNative.GetFileType(handle);
            if (fileType != WindowsNative.FileTypeDisk)
            {
                throw new UnauthorizedAccessException("Connection file must be a regular disk file.");
            }

            if (!WindowsNative.GetFileInformationByHandle(handle, out var fileInfo))
            {
                var error = Marshal.GetLastWin32Error();
                throw new UnauthorizedAccessException(
                    $"Failed to inspect open Windows file handle (Win32 error {error})."
                );
            }

            ValidateWindowsFileAttributes((FileAttributes)fileInfo.FileAttributes, expectDirectory);

            var secResult = WindowsNative.GetSecurityInfo(
                handle,
                WindowsNative.SeFileObject,
                WindowsNative.OwnerSecurityInformation | WindowsNative.DaclSecurityInformation,
                out var ownerSidPtr,
                out _,
                out var daclPtr,
                out _,
                out var securityDescriptor
            );
            if (secResult != 0 || securityDescriptor == IntPtr.Zero)
            {
                throw new UnauthorizedAccessException(
                    $"Failed to read Windows handle security descriptor (error {secResult})."
                );
            }

            VerifyWindowsSecurityDescriptor(ownerSidPtr, daclPtr, securityDescriptor, expectedUserSid);
        }

        private static void ValidateWindowsFileAttributes(FileAttributes fileAttrs, bool expectDirectory)
        {
            if ((fileAttrs & FileAttributes.ReparsePoint) != 0)
            {
                throw new UnauthorizedAccessException(
                    "Connection file path must not be a reparse point or symbolic link."
                );
            }

            var isDir = (fileAttrs & FileAttributes.Directory) != 0;
            if (expectDirectory && !isDir)
            {
                throw new UnauthorizedAccessException("Connection file parent path must be a directory.");
            }

            if (!expectDirectory && isDir)
            {
                throw new UnauthorizedAccessException("Connection file path must be a regular file, not a directory.");
            }
        }

        private static void VerifyWindowsSecurityDescriptor(
            IntPtr ownerSidPtr,
            IntPtr daclPtr,
            IntPtr securityDescriptor,
            byte[] expectedUserSid
        )
        {
            var sidHandle = GCHandle.Alloc(expectedUserSid, GCHandleType.Pinned);
            try
            {
                var expectedSidPtr = sidHandle.AddrOfPinnedObject();
                if (ownerSidPtr == IntPtr.Zero || !WindowsNative.EqualSid(ownerSidPtr, expectedSidPtr))
                {
                    throw new UnauthorizedAccessException(
                        "Connection file or parent directory must be owned by the current user."
                    );
                }

                if (!WindowsNative.GetSecurityDescriptorControl(securityDescriptor, out var control, out _))
                {
                    throw new UnauthorizedAccessException(
                        "Failed to inspect Windows security descriptor control flags."
                    );
                }

                if ((control & WindowsNative.SeDaclProtected) == 0)
                {
                    throw new UnauthorizedAccessException(
                        "Connection file or parent directory must have a protected DACL without ACL inheritance."
                    );
                }

                if (daclPtr == IntPtr.Zero)
                {
                    throw new UnauthorizedAccessException(
                        "Connection file or parent directory must have an explicit DACL."
                    );
                }

                var aclSizeInfo = new WindowsNative.AclSizeInformation();
                if (
                    !WindowsNative.GetAclInformation(
                        daclPtr,
                        ref aclSizeInfo,
                        (uint)Marshal.SizeOf<WindowsNative.AclSizeInformation>(),
                        WindowsNative.AclSizeInformationClass
                    )
                )
                {
                    throw new UnauthorizedAccessException("Failed to inspect Windows DACL entries.");
                }

                for (uint i = 0; i < aclSizeInfo.AceCount; i++)
                {
                    if (!WindowsNative.GetAce(daclPtr, i, out var acePtr) || acePtr == IntPtr.Zero)
                    {
                        throw new UnauthorizedAccessException("Failed to read Windows DACL entry.");
                    }

                    var aceType = Marshal.ReadByte(acePtr, 0);
                    if (aceType == WindowsNative.AccessAllowedAceType)
                    {
                        var aceSidPtr = IntPtr.Add(acePtr, 8);
                        if (!WindowsNative.EqualSid(aceSidPtr, expectedSidPtr))
                        {
                            throw new UnauthorizedAccessException(
                                "Connection file or parent directory grants access to principals other than the current user."
                            );
                        }
                    }
                    else if (aceType != WindowsNative.AccessDeniedAceType)
                    {
                        throw new UnauthorizedAccessException(
                            "Connection file or parent directory contains unsupported ACL entries."
                        );
                    }
                }
            }
            finally
            {
                sidHandle.Free();
                _ = WindowsNative.LocalFree(securityDescriptor);
            }
        }

        private static (byte[] SidBytes, string SidString) GetWindowsCurrentUserSid()
        {
            if (
                !WindowsNative.OpenProcessToken(
                    WindowsNative.GetCurrentProcess(),
                    WindowsNative.TokenQuery,
                    out var tokenHandle
                )
            )
            {
                throw new UnauthorizedAccessException("Failed to open current process token.");
            }

            try
            {
                _ = WindowsNative.GetTokenInformation(
                    tokenHandle,
                    WindowsNative.TokenUserClass,
                    IntPtr.Zero,
                    0,
                    out var requiredSize
                );
                if (requiredSize == 0)
                {
                    throw new UnauthorizedAccessException("Failed to query current Windows user SID length.");
                }

                var buffer = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    if (
                        !WindowsNative.GetTokenInformation(
                            tokenHandle,
                            WindowsNative.TokenUserClass,
                            buffer,
                            requiredSize,
                            out _
                        )
                    )
                    {
                        throw new UnauthorizedAccessException("Failed to query current Windows user SID.");
                    }

                    var sidPtr = Marshal.ReadIntPtr(buffer, 0);
                    var sidLength = WindowsNative.GetLengthSid(sidPtr);
                    var sidBytes = new byte[sidLength];
                    Marshal.Copy(sidPtr, sidBytes, 0, (int)sidLength);

                    if (!WindowsNative.ConvertSidToStringSid(sidPtr, out var sidStringPtr))
                    {
                        throw new UnauthorizedAccessException("Failed to convert current Windows user SID to string.");
                    }

                    try
                    {
                        var sidString = Marshal.PtrToStringUni(sidStringPtr);
                        if (string.IsNullOrEmpty(sidString))
                        {
                            throw new UnauthorizedAccessException("Converted Windows user SID string was empty.");
                        }

                        return (sidBytes, sidString!);
                    }
                    finally
                    {
                        _ = WindowsNative.LocalFree(sidStringPtr);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                _ = WindowsNative.CloseHandle(tokenHandle);
            }
        }

        private static void TryDeleteTempFile(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static class UnixNative
        {
            internal const int OpenReadOnly = 0;
            internal const int OpenReadWrite = 2;
            internal const int Mode0600 = 0x180;
            internal const uint ModeTypeMask = 0xF000;
            internal const uint ModeDirectory = 0x4000;
            internal const uint ModeRegularFile = 0x8000;
            internal const uint ModeSymlink = 0xA000;
            internal const uint ModeGroupOtherMask = 0x3F;
            internal const int ErrnoNoEntry = 2;
            internal const int ErrnoIntr = 4;
            internal const int LockExclusive = 2;
            internal const int LockNonBlocking = 4;
            internal const int LockUnlock = 8;

            internal static int GetOpenCreateFlag() =>
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 0x0200 : 0x0040;

            internal static int GetOpenNonBlockFlag() =>
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 0x0004 : 0x0800;

            internal static int GetErrnoWouldBlock() => RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 35 : 11;

#if !NET7_0_OR_GREATER
            internal const int OpenWriteOnly = 1;
            internal const int Mode0700 = 0x1C0;
            internal const int ErrnoExists = 17;

            internal static int GetOpenExclusiveFlag() =>
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 0x0800 : 0x0080;

            [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
            internal static extern int Mkdir(byte[] pathname, int mode);
#endif

            internal static int GetOpenNoFollowFlag()
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    return 0x0100;
                }

                return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0x10000 : 0x20000;
            }

            internal static int GetErrnoLoop() => RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 62 : 40;

            [DllImport("libc", EntryPoint = "open", SetLastError = true)]
            internal static extern int Open(byte[] pathname, int flags, int mode);

            [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
            internal static extern int Flock(int fd, int operation);

            [DllImport("libc", EntryPoint = "read", SetLastError = true)]
            internal static extern IntPtr Read(int fd, byte[] buf, IntPtr count);

#if !NET7_0_OR_GREATER
            [DllImport("libc", EntryPoint = "write", SetLastError = true)]
            internal static extern IntPtr Write(int fd, byte[] buf, IntPtr count);
#endif

            [DllImport("libc", EntryPoint = "close", SetLastError = true)]
            internal static extern int Close(int fd);

            [DllImport("libc", EntryPoint = "rename", SetLastError = true)]
            internal static extern int Rename(byte[] oldPath, byte[] newPath);

            [DllImport("libc", EntryPoint = "geteuid")]
            internal static extern uint GetEffectiveUserId();

            [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
            internal static extern int LStat(byte[] pathname, byte[] statBuffer);

            [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
            internal static extern int LStatInode64(byte[] pathname, byte[] statBuffer);

            [DllImport("libc", EntryPoint = "__lxstat", SetLastError = true)]
            internal static extern int LxStat(int version, byte[] pathname, byte[] statBuffer);

            [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
            internal static extern int FStat(int fd, byte[] statBuffer);

            [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
            internal static extern int FStatInode64(int fd, byte[] statBuffer);

            [DllImport("libc", EntryPoint = "__fxstat", SetLastError = true)]
            internal static extern int FxStat(int version, int fd, byte[] statBuffer);
        }

        private static class WindowsNative
        {
            internal const uint GenericRead = 0x80000000;
            internal const uint GenericWrite = 0x40000000;
            internal const uint FileShareRead = 0x00000001;
            internal const uint CreateNew = 1;
            internal const uint OpenExisting = 3;
            internal const uint OpenAlways = 4;
            internal const uint FileAttributeNormal = 0x80;
            internal const uint FileFlagOpenReparsePoint = 0x00200000;
            internal const uint FileTypeDisk = 1;
            internal const uint InvalidFileAttributes = 0xFFFFFFFF;
            internal const uint MoveFileReplaceExisting = 0x1;
            internal const int ErrorFileNotFound = 2;
            internal const int ErrorPathNotFound = 3;
            internal const int ErrorAccessDenied = 5;
            internal const int ErrorSharingViolation = 32;
            internal const int ErrorAlreadyExists = 183;
            internal const uint TokenQuery = 0x0008;
            internal const int TokenUserClass = 1;
            internal const int SeFileObject = 1;
            internal const uint OwnerSecurityInformation = 0x00000001;
            internal const uint DaclSecurityInformation = 0x00000004;
            internal const ushort SeDaclProtected = 0x1000;
            internal const int AclSizeInformationClass = 2;
            internal const byte AccessAllowedAceType = 0;
            internal const byte AccessDeniedAceType = 1;

            [StructLayout(LayoutKind.Sequential)]
            internal struct SecurityAttributes
            {
                public int Length;
                public IntPtr SecurityDescriptor;

                [MarshalAs(UnmanagedType.Bool)]
                public bool InheritHandle;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct AclSizeInformation
            {
                public uint AceCount;
                public uint AclBytesInUse;
                public uint AclBytesFree;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct ByHandleFileInformation
            {
                public uint FileAttributes;
                public uint CreationTimeLow;
                public uint CreationTimeHigh;
                public uint LastAccessTimeLow;
                public uint LastAccessTimeHigh;
                public uint LastWriteTimeLow;
                public uint LastWriteTimeHigh;
                public uint VolumeSerialNumber;
                public uint FileSizeHigh;
                public uint FileSizeLow;
                public uint NumberOfLinks;
                public uint FileIndexHigh;
                public uint FileIndexLow;
            }

            [DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
            internal static extern IntPtr GetCurrentProcess();

            [DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);

            [DllImport("kernel32.dll", EntryPoint = "LocalFree", SetLastError = true)]
            internal static extern IntPtr LocalFree(IntPtr handle);

            [DllImport(
                "kernel32.dll",
                EntryPoint = "GetFileAttributesW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            internal static extern uint GetFileAttributes(string fileName);

            [DllImport(
                "kernel32.dll",
                EntryPoint = "CreateDirectoryW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CreateDirectory(string pathName, ref SecurityAttributes securityAttributes);

            [DllImport(
                "kernel32.dll",
                EntryPoint = "CreateFileW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            internal static extern SafeFileHandle CreateFile(
                string fileName,
                uint desiredAccess,
                uint shareMode,
                ref SecurityAttributes securityAttributes,
                uint creationDisposition,
                uint flagsAndAttributes,
                IntPtr templateFile
            );

            [DllImport(
                "kernel32.dll",
                EntryPoint = "CreateFileW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            internal static extern SafeFileHandle CreateFileNoSecurityAttributes(
                string fileName,
                uint desiredAccess,
                uint shareMode,
                IntPtr securityAttributes,
                uint creationDisposition,
                uint flagsAndAttributes,
                IntPtr templateFile
            );

            [DllImport("kernel32.dll", EntryPoint = "GetFileType", SetLastError = true)]
            internal static extern uint GetFileType(SafeFileHandle fileHandle);

            [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetFileInformationByHandle(
                SafeFileHandle fileHandle,
                out ByHandleFileInformation fileInformation
            );

            [DllImport(
                "kernel32.dll",
                EntryPoint = "MoveFileExW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);

            [DllImport("advapi32.dll", EntryPoint = "OpenProcessToken", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool OpenProcessToken(
                IntPtr processHandle,
                uint desiredAccess,
                out IntPtr tokenHandle
            );

            [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetTokenInformation(
                IntPtr tokenHandle,
                int tokenInformationClass,
                IntPtr tokenInformation,
                uint tokenInformationLength,
                out uint returnLength
            );

            [DllImport("advapi32.dll", EntryPoint = "GetLengthSid")]
            internal static extern uint GetLengthSid(IntPtr sid);

            [DllImport("advapi32.dll", EntryPoint = "EqualSid")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool EqualSid(IntPtr sid1, IntPtr sid2);

            [DllImport(
                "advapi32.dll",
                EntryPoint = "ConvertSidToStringSidW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr stringSid);

            [DllImport(
                "advapi32.dll",
                EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true,
                SetLastError = true
            )]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
                string stringSecurityDescriptor,
                uint stringSdRevision,
                out IntPtr securityDescriptor,
                out uint securityDescriptorSize
            );

            [DllImport(
                "advapi32.dll",
                EntryPoint = "GetNamedSecurityInfoW",
                CharSet = CharSet.Unicode,
                ExactSpelling = true
            )]
            internal static extern uint GetNamedSecurityInfo(
                string objectName,
                int objectType,
                uint securityInfo,
                out IntPtr sidOwner,
                out IntPtr sidGroup,
                out IntPtr dacl,
                out IntPtr sacl,
                out IntPtr securityDescriptor
            );

            [DllImport("advapi32.dll", EntryPoint = "GetSecurityInfo", ExactSpelling = true)]
            internal static extern uint GetSecurityInfo(
                SafeFileHandle handle,
                int objectType,
                uint securityInfo,
                out IntPtr sidOwner,
                out IntPtr sidGroup,
                out IntPtr dacl,
                out IntPtr sacl,
                out IntPtr securityDescriptor
            );

            [DllImport("advapi32.dll", EntryPoint = "GetSecurityDescriptorControl", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetSecurityDescriptorControl(
                IntPtr securityDescriptor,
                out ushort control,
                out uint revision
            );

            [DllImport("advapi32.dll", EntryPoint = "GetAclInformation", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetAclInformation(
                IntPtr acl,
                ref AclSizeInformation aclInformation,
                uint aclInformationLength,
                int aclInformationClass
            );

            [DllImport("advapi32.dll", EntryPoint = "GetAce", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetAce(IntPtr acl, uint aceIndex, out IntPtr ace);
        }
    }
}
