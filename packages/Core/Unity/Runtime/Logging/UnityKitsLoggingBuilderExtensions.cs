using System;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using ZLogger;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    /// <summary>
    /// <see cref="ILoggingBuilder"/> に対して UnityKits.Logging の各機能を追加する拡張メソッド群です。
    /// </summary>
    public static class UnityKitsLoggingBuilderExtensions
    {
        /// <summary>
        /// 指定した出力先ディレクトリへローリングファイルロガーを追加します。
        /// </summary>
        /// <param name="builder">構成対象の <see cref="ILoggingBuilder"/>。</param>
        /// <param name="logDirectory">ログ出力先ディレクトリパス。</param>
        /// <param name="configure">追加のオプション構成デリゲート。</param>
        /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> または <paramref name="logDirectory"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="logDirectory"/> が空文字列または空白文字のみの場合、あるいは構成オプションが不正な場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException">容量またはローリングサイズの設定値が 0 以下の場合。</exception>
        public static ILoggingBuilder AddRollingFile(
            this ILoggingBuilder builder,
            string logDirectory,
            Action<RollingFileLoggerOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (logDirectory is null)
            {
                throw new ArgumentNullException(nameof(logDirectory));
            }

            if (string.IsNullOrWhiteSpace(logDirectory))
            {
                throw new ArgumentException("Log directory must not be empty or white space.", nameof(logDirectory));
            }

            return builder.AddRollingFile(options =>
            {
                options.LogDirectory = logDirectory;
                configure?.Invoke(options);
            });
        }

        /// <summary>
        /// ローリングファイルロガーを <see cref="ILoggingBuilder"/> へ追加します。
        /// </summary>
        /// <remarks>
        /// Unity 環境で <see cref="RollingFileLoggerOptions.LogDirectory"/> が未指定（<see langword="null"/>）の場合は
        /// <c>UnityLoggingPaths.DefaultLogDirectory</c> が自動的に補完されます。
        /// ファイル名に含まれる日時部分は ZLogger のローリング境界判定と整合させ、タイムゾーン差や DST による衝突を防ぐため UTC 基準で生成されます。
        /// </remarks>
        /// <param name="builder">構成対象の <see cref="ILoggingBuilder"/>。</param>
        /// <param name="configure">ローリングファイル出力のオプション構成デリゲート。</param>
        /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> が <see langword="null"/> の場合、または構成された接頭辞が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException">ログディレクトリまたはファイル名接頭辞が不正な場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException">容量・ローリングサイズの設定値が 0 以下、またはローリング間隔が未定義値の場合。</exception>
        public static ILoggingBuilder AddRollingFile(
            this ILoggingBuilder builder,
            Action<RollingFileLoggerOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new RollingFileLoggerOptions();
            configure?.Invoke(options);

#if UNITY_5_3_OR_NEWER
            if (options.LogDirectory is null)
            {
                options.LogDirectory = UnityLoggingPaths.DefaultLogDirectory;
            }
#endif

            options.Validate(allowEmptyDirectory: false);

            var logDirectory = options.LogDirectory!;
            var maxTotalBytes = options.MaxTotalBytes;
            var rollingSizeKB = options.RollingSizeKB;
            var rollingInterval = options.RollingInterval;
            var fileNamePrefix = options.FileNamePrefix;
            var timeProvider = options.TimeProvider;
            var configureZLogger = options.ConfigureZLogger;

            try
            {
                Directory.CreateDirectory(logDirectory);
            }
            catch (IOException)
            {
                // ディレクトリ作成に失敗しても起動クラッシュを防ぐ
            }
            catch (UnauthorizedAccessException)
            {
                // 権限不足でも起動クラッシュを防ぐ
            }

            LogFileRetention.Prune(logDirectory, maxTotalBytes, fileNamePrefix);

            // グローバル最小レベルはホスト側の責務とするためここでは SetMinimumLevel を変更しない
            builder.AddZLoggerRollingFile(zloggerOptions =>
            {
                zloggerOptions.FilePathSelector = (timestamp, sequenceNumber) =>
                {
                    LogFileRetention.Prune(logDirectory, maxTotalBytes, fileNamePrefix);
                    var utcTimestamp = timestamp.ToUniversalTime();
                    var datePart = rollingInterval switch
                    {
                        RollingInterval.Hour => utcTimestamp.ToString("yyyy-MM-dd_HH", CultureInfo.InvariantCulture),
                        RollingInterval.Month => utcTimestamp.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                        RollingInterval.Year => utcTimestamp.ToString("yyyy", CultureInfo.InvariantCulture),
                        _ => utcTimestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    };
                    var fileName = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}-{1}_{2:000}.log",
                        fileNamePrefix,
                        datePart,
                        sequenceNumber
                    );
                    return Path.Combine(logDirectory, fileName);
                };
                zloggerOptions.RollingInterval = rollingInterval;
                zloggerOptions.RollingSizeKB = rollingSizeKB;
                if (timeProvider is not null)
                {
                    zloggerOptions.TimeProvider = timeProvider;
                }

                configureZLogger?.Invoke(zloggerOptions);
            });

            return builder;
        }

        /// <summary>
        /// 指定した <see cref="LogBuffer"/> へログを蓄積するプロバイダを追加します。
        /// </summary>
        /// <param name="builder">構成対象の <see cref="ILoggingBuilder"/>。</param>
        /// <param name="buffer">ログエントリを書き込む対象の <see cref="LogBuffer"/>。</param>
        /// <param name="timeProvider">タイムスタンプ取得に使用する <see cref="TimeProvider"/>。省略時はシステム既定を使用します。</param>
        /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> または <paramref name="buffer"/> が <see langword="null"/> の場合。</exception>
        public static ILoggingBuilder AddLogBuffer(
            this ILoggingBuilder builder,
            LogBuffer buffer,
            TimeProvider? timeProvider = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            builder.AddProvider(new LogBufferProvider(buffer, timeProvider));
            return builder;
        }

        /// <summary>
        /// 実行時に動的な最小レベル・カテゴリ別レベル切り替えを行う <see cref="LogLevelFilter"/> を接続します。
        /// </summary>
        /// <param name="builder">構成対象の <see cref="ILoggingBuilder"/>。</param>
        /// <param name="filter">適用する <see cref="LogLevelFilter"/>。</param>
        /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> または <paramref name="filter"/> が <see langword="null"/> の場合。</exception>
        public static ILoggingBuilder AddLogLevelFilter(this ILoggingBuilder builder, LogLevelFilter filter)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            // MEL 側の既定フロアで動的レベル変更が塞がれないよう Trace まで下げる
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddFilter((category, level) => filter.IsEnabled(category, level));
            return builder;
        }
    }
}
