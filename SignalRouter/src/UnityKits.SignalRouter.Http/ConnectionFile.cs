using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter.Http
{
    public sealed class ConnectionFileData
    {
        [JsonPropertyName("protocolVersion")]
        public int ProtocolVersion { get; set; } = ConnectionFile.CurrentProtocolVersion;

        [JsonPropertyName("pid")]
        public int ProcessId { get; set; }

        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;

        [JsonPropertyName("port")]
        public int Port { get; set; }

        [JsonPropertyName("token")]
        public string Token { get; set; } = string.Empty;

        [JsonPropertyName("startedAtUtc")]
        public DateTimeOffset StartedAtUtc { get; set; }
    }

    public static class ConnectionFile
    {
        public const int CurrentProtocolVersion = 1;
        private const int OwnerOnlyFileMode = 0x180;

        private static class NativeMethods
        {
            [SuppressMessage("Globalization", "CA2101", Justification = "libc chmod takes a byte string path; .NET marshals CharSet.Ansi strings as UTF-8 on Unix, matching filesystem encoding.")]
            [DllImport("libc", EntryPoint = "chmod", CharSet = CharSet.Ansi, SetLastError = true)]
            internal static extern int Chmod(string path, int mode);
        }

        public static void Write(string path, ConnectionFileData data)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(data, SignalRouterWireJson.Options);
            var bytes = Encoding.UTF8.GetBytes(json);
            var tempPath = fullPath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        _ = NativeMethods.Chmod(tempPath, OwnerOnlyFileMode);
                    }

                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }

                File.Move(tempPath, fullPath);
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    _ = NativeMethods.Chmod(fullPath, OwnerOnlyFileMode);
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

                throw;
            }
        }

        public static ConnectionFileData Read(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Connection file path must not be empty.", nameof(path));
            }

            var content = File.ReadAllText(path, Encoding.UTF8);
            var data = JsonSerializer.Deserialize<ConnectionFileData>(content, SignalRouterWireJson.Options);
            if (data == null)
            {
                throw new InvalidDataException("Connection file is empty or invalid.");
            }

            if (string.IsNullOrWhiteSpace(data.Url) && data.Port > 0)
            {
                data.Url = "http://127.0.0.1:" + data.Port + "/";
            }

            return data;
        }

        public static bool TryRead(string path, out ConnectionFileData? data)
        {
            data = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            try
            {
                data = Read(path);
                return !string.IsNullOrWhiteSpace(data.Url) && !string.IsNullOrWhiteSpace(data.Token);
            }
            catch (Exception exception) when (exception is IOException || exception is JsonException || exception is InvalidDataException)
            {
                data = null;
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
        }
    }
}
