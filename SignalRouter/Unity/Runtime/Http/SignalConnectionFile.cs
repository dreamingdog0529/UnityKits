using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace UnityKits.SignalRouter.Http
{
    /// <summary>
    /// Represents connection metadata written by a running <see cref="SignalHttpServer"/> for local client discovery.
    /// </summary>
    public sealed class SignalConnectionInfo
    {
        /// <summary>
        /// Gets or sets the HTTP protocol version supported by the server.
        /// </summary>
        public int ProtocolVersion { get; set; } = SignalConnectionFile.CurrentProtocolVersion;

        /// <summary>
        /// Gets or sets the OS process identifier of the server process.
        /// </summary>
        public int ProcessId { get; set; }

        /// <summary>
        /// Gets or sets the base loopback URL of the HTTP server.
        /// </summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the listening TCP port number of the HTTP server.
        /// </summary>
        public int Port { get; set; }

        /// <summary>
        /// Gets or sets the Bearer authentication token required by the server.
        /// </summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the UTC timestamp when the server started.
        /// </summary>
        public DateTimeOffset StartedAtUtc { get; set; }
    }

    /// <summary>
    /// Provides atomic read, write, delete, and process liveness helpers for SignalRouter connection files.
    /// </summary>
    public static class SignalConnectionFile
    {
        /// <summary>
        /// The current HTTP connection protocol version.
        /// </summary>
        public const int CurrentProtocolVersion = 1;

        /// <summary>
        /// The default filename for a SignalRouter connection file.
        /// </summary>
        public const string DefaultFileName = "signalrouter.json";

        private static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        /// <summary>
        /// Atomically writes connection metadata to the specified file path.
        /// </summary>
        /// <param name="path">The destination file path.</param>
        /// <param name="info">The connection metadata to serialize.</param>
        public static void Write(string path, SignalConnectionInfo info)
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
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(info, _writeOptions);
            var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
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
                }
                else
                {
                    File.WriteAllText(tempPath, json, Encoding.UTF8);
                }
#else
                File.WriteAllText(tempPath, json, Encoding.UTF8);
#endif

                if (File.Exists(fullPath))
                {
                    File.Replace(tempPath, fullPath, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(tempPath, fullPath);
                }
            }
            catch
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

                throw;
            }
        }

        /// <summary>
        /// Reads and validates connection metadata from the specified file path.
        /// </summary>
        /// <param name="path">The path to the connection file.</param>
        /// <returns>The deserialized <see cref="SignalConnectionInfo"/>.</returns>
        public static SignalConnectionInfo Read(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            var info = JsonSerializer.Deserialize<SignalConnectionInfo>(json, SignalHttpJson.Options)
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
        /// Attempts to read and validate connection metadata from the specified file path without throwing on common I/O or format errors.
        /// </summary>
        /// <param name="path">The path to the connection file.</param>
        /// <param name="info">When this method returns <see langword="true"/>, contains the deserialized connection info; otherwise, <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if the file was read and parsed successfully; otherwise, <see langword="false"/>.</returns>
        public static bool TryRead(string path, out SignalConnectionInfo? info)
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
        /// Deletes the connection file at the specified path if it exists, ignoring I/O and permission errors.
        /// </summary>
        /// <param name="path">The path to the connection file to delete.</param>
        public static void Delete(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>
        /// Determines whether a process with the specified identifier is currently running.
        /// </summary>
        /// <param name="processId">The OS process identifier to check.</param>
        /// <returns><see langword="true"/> if the process exists and has not exited; otherwise, <see langword="false"/>.</returns>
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
    }
}
