#nullable enable
using System.IO;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ZLogger;
using ZLogger.Unity;

namespace UnityKits.Logging
{
    /// <summary>
    /// Unity コンソールへの出力を含む既定の <see cref="ILoggerFactory"/> 生成。
    /// ZLogger の UPM パッケージ（com.cysharp.zlogger）がある環境でのみ有効になる。
    /// </summary>
    public static class UnityKitsLoggerFactoryWithUnityDebug
    {
        /// <summary>Unity コンソール＋ローリングファイルの既定構成で生成する</summary>
        public static ILoggerFactory CreateDefault() => CreateDefault(new LogLevelController(), new LogBuffer());

        /// <summary>レベル制御とログバッファを指定し、Unity コンソール＋ローリングファイルの既定構成で生成する</summary>
        public static ILoggerFactory CreateDefault(LogLevelController levelController, LogBuffer buffer) => UnityKitsLoggerFactory.Create(Path.Combine(Application.persistentDataPath, "Logs"), levelController, buffer, builder => builder.AddZLoggerUnityDebug());
    }
}
