using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace UnityKits.SignalRouter.Http
{
    public sealed class SignalConnectionInfo
    {
        public int ProtocolVersion { get; set; } = SignalConnectionFile.CurrentProtocolVersion;

        public int ProcessId { get; set; }

        public string Url { get; set; } = string.Empty;

        public int Port { get; set; }

        public string Token { get; set; } = string.Empty;

        public DateTimeOffset StartedAtUtc { get; set; }
    }

    public static class SignalConnectionFile
    {
        public const int CurrentProtocolVersion = 1;
        public const string DefaultFileName = "signalrouter.json";

        private static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        public static void Write(string path, SignalConnectionInfo info)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            if (info is null)
            {
                throw new ArgumentNullException(nameof(info));
            }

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

        public static SignalConnectionInfo Read(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            var info = JsonSerializer.Deserialize<SignalConnectionInfo>(json, SignalHttpJson.Options)
                ?? throw new InvalidDataException("Connection file deserialized to null.");

            if (string.IsNullOrWhiteSpace(info.Url) && info.Port > 0)
            {
                info.Url = "http://127.0.0.1:" + info.Port + "/";
            }

            return info;
        }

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
