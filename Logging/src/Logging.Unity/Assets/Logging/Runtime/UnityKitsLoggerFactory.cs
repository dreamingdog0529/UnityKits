#nullable enable
using System;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ZLogger;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    /// <summary>
    /// 全体で使う <see cref="ILoggerFactory"/> の生成を担う。
    /// 既定構成ではコンソールと、Application.persistentDataPath 配下の
    /// Logs フォルダへのローリングファイル（日次・1MB）へ出力する。Unity コンソールへの出力は、
    /// ZLogger の UPM パッケージがある環境では UnityKitsLoggerFactoryWithUnityDebug が担う。
    /// </summary>
    public static class UnityKitsLoggerFactory
    {
        /// <summary>既定の出力先（ログバッファ＋ローリングファイル）で生成する</summary>
        public static ILoggerFactory CreateDefault() => Create(Path.Combine(Application.persistentDataPath, "Logs"));

        /// <summary>レベル制御とログバッファを指定し、既定の出力先（ログバッファ＋ローリングファイル）で生成する</summary>
        public static ILoggerFactory CreateDefault(LogLevelController levelController, LogBuffer buffer) => Create(Path.Combine(Application.persistentDataPath, "Logs"), levelController, buffer);

        /// <summary>ローリングファイルの出力先フォルダを指定して生成する</summary>
        public static ILoggerFactory Create(string logDirectory) => Create(logDirectory, new LogLevelController(), new LogBuffer());

        /// <summary>
        /// ローリングファイルの出力先フォルダ、レベル制御、ログバッファを指定して生成する。
        /// 出力可否は <see cref="LogLevelController"/> を都度参照するため、最小レベルの実行時変更が即座に効く。
        /// </summary>
        public static ILoggerFactory Create(string logDirectory, LogLevelController levelController, LogBuffer buffer, Action<ILoggingBuilder>? configureProviders = null)
        {
            if (logDirectory is null)
                throw new ArgumentNullException(nameof(logDirectory));
            if (levelController is null)
                throw new ArgumentNullException(nameof(levelController));
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            Directory.CreateDirectory(logDirectory);
            LogFileRetention.Prune(logDirectory);

            return LoggerFactory.Create(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Trace);
                builder.AddFilter((category, level) => levelController.IsEnabled(category ?? string.Empty, level));
                builder.AddProvider(new LogBufferProvider(buffer));
                configureProviders?.Invoke(builder);
                builder.AddZLoggerRollingFile(options =>
                {
                    options.FilePathSelector = (timestamp, sequenceNumber) =>
                    {
                        LogFileRetention.Prune(logDirectory);
                        return Path.Combine(logDirectory, string.Format(CultureInfo.InvariantCulture, "app-{0:yyyy-MM-dd}_{1:000}.log", timestamp.ToLocalTime(), sequenceNumber));
                    };
                    options.RollingInterval = RollingInterval.Day;
                    options.RollingSizeKB = 1024;
                });
            });
        }

        /// <summary>任意のプロバイダ構成で生成する（テスト用）</summary>
        public static ILoggerFactory Create(Action<ILoggingBuilder> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));
            return LoggerFactory.Create(configure);
        }
    }
}
