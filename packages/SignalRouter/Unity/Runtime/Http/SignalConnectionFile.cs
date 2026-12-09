using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace UnityKits.SignalRouter.Http
{
    /// <summary>
    /// ローカルクライアントの検出用に実行中の <see cref="SignalHttpServer"/> が書き込む接続メタデータ
    /// </summary>
    public sealed class SignalConnectionInfo
    {
        /// <summary>
        /// サーバーがサポートする HTTP プロトコルバージョンの取得と設定
        /// </summary>
        public int ProtocolVersion { get; set; } = SignalConnectionFile.CurrentProtocolVersion;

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
    /// SignalRouter 接続ファイルに対するアトミックな読み取り、書き込み、削除とプロセス生存確認のヘルパー
    /// </summary>
    public static class SignalConnectionFile
    {
        /// <summary>
        /// 現在の HTTP 接続プロトコルバージョン
        /// </summary>
        public const int CurrentProtocolVersion = 1;

        /// <summary>
        /// SignalRouter 接続ファイルの既定のファイル名
        /// </summary>
        public const string DefaultFileName = "signalrouter.json";

        private static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        /// <summary>
        /// 指定されたファイルパスへの接続メタデータのアトミックな書き込み
        /// </summary>
        /// <param name="path">書き込み先のファイルパス</param>
        /// <param name="info">シリアル化する接続メタデータ</param>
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
        /// 指定されたファイルパスからの接続メタデータの読み取りと検証
        /// </summary>
        /// <param name="path">接続ファイルのパス</param>
        /// <returns>逆シリアル化された <see cref="SignalConnectionInfo"/></returns>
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
        /// 一般的な I/O エラーや形式エラーで例外をスローせずに、指定されたファイルパスから接続メタデータを読み取り検証する試行
        /// </summary>
        /// <param name="path">接続ファイルのパス</param>
        /// <param name="info">このメソッドが <see langword="true"/> を返す場合は逆シリアル化された接続情報、それ以外の場合は <see langword="null"/></param>
        /// <returns>ファイルの読み取りと解析が成功した場合は <see langword="true"/>、それ以外の場合は <see langword="false"/></returns>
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
        /// 指定されたパスの接続ファイルが存在する場合の削除（I/O エラーと権限エラーは無視）
        /// </summary>
        /// <param name="path">削除する接続ファイルのパス</param>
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
    }
}
