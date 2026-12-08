using System;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    /// <summary>
    /// ローリングファイルロガーの出力先や保持容量・ローテーション間隔を構成するためのオプションです。
    /// </summary>
    public sealed class RollingFileLoggerOptions
    {
        /// <summary>
        /// 既定のログ総保持上限バイト数（32 MiB）です。
        /// </summary>
        public const long DefaultMaxTotalBytes = 32L * 1024 * 1024;

        /// <summary>
        /// 既定の 1 ファイルあたりローリングサイズ上限（1024 KB）です。
        /// </summary>
        public const int DefaultRollingSizeKB = 1024;

        /// <summary>
        /// 既定のログファイル名接頭辞（<c>"app"</c>）です。
        /// </summary>
        public const string DefaultFileNamePrefix = LogFileRetention.DefaultFileNamePrefix;

        /// <summary>
        /// ログファイルの出力先ディレクトリパスを取得または設定します。
        /// </summary>
        public string? LogDirectory { get; set; }

        /// <summary>
        /// 保持するログファイルの総容量上限（バイト単位）を取得または設定します。
        /// </summary>
        public long MaxTotalBytes { get; set; } = DefaultMaxTotalBytes;

        /// <summary>
        /// 単一ログファイルのローリングサイズ上限（KB 単位）を取得または設定します。
        /// </summary>
        public int RollingSizeKB { get; set; } = DefaultRollingSizeKB;

        /// <summary>
        /// 日時ベースのローリング間隔を取得または設定します。
        /// </summary>
        public RollingInterval RollingInterval { get; set; } = RollingInterval.Day;

        /// <summary>
        /// ログファイル名の先頭に付与する接頭辞を取得または設定します。
        /// </summary>
        public string FileNamePrefix { get; set; } = DefaultFileNamePrefix;

        /// <summary>
        /// ファイル名およびログ時刻の基準として使用する <see cref="System.TimeProvider"/> を取得または設定します。
        /// </summary>
        public TimeProvider? TimeProvider { get; set; }

        /// <summary>
        /// 内部の ZLogger ローリングファイル設定を追加でカスタマイズするデリゲートを取得または設定します。
        /// </summary>
        public Action<ZLoggerRollingFileOptions>? ConfigureZLogger { get; set; }

        /// <summary>
        /// ログ出力先ディレクトリを設定します。
        /// </summary>
        /// <param name="directory">ログ出力先ディレクトリパス。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="directory"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="directory"/> が空文字列または空白文字のみの場合。</exception>
        public RollingFileLoggerOptions WithLogDirectory(string directory)
        {
            if (directory is null)
            {
                throw new ArgumentNullException(nameof(directory));
            }

            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Log directory must not be empty or white space.", nameof(directory));
            }

            LogDirectory = directory;
            return this;
        }

        /// <summary>
        /// 保持するログファイルの総容量上限（バイト単位）を設定します。
        /// </summary>
        /// <param name="maxTotalBytes">総容量上限（1 以上）。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTotalBytes"/> が 0 以下の場合。</exception>
        public RollingFileLoggerOptions WithMaxTotalBytes(long maxTotalBytes)
        {
            if (maxTotalBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTotalBytes),
                    maxTotalBytes,
                    "MaxTotalBytes must be greater than zero."
                );
            }

            MaxTotalBytes = maxTotalBytes;
            return this;
        }

        /// <summary>
        /// 単一ログファイルのローリングサイズ上限（KB 単位）を設定します。
        /// </summary>
        /// <param name="rollingSizeKB">ローリングサイズ上限（1 以上）。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="rollingSizeKB"/> が 0 以下の場合。</exception>
        public RollingFileLoggerOptions WithRollingSizeKB(int rollingSizeKB)
        {
            if (rollingSizeKB <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rollingSizeKB),
                    rollingSizeKB,
                    "RollingSizeKB must be greater than zero."
                );
            }

            RollingSizeKB = rollingSizeKB;
            return this;
        }

        /// <summary>
        /// 日時ベースのローリング間隔を設定します。
        /// </summary>
        /// <param name="interval">ローリング間隔。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="interval"/> が未定義の <see cref="ZLogger.Providers.RollingInterval"/> 値の場合。</exception>
        public RollingFileLoggerOptions WithRollingInterval(RollingInterval interval)
        {
            ValidateRollingInterval(interval, nameof(interval));
            RollingInterval = interval;
            return this;
        }

        /// <summary>
        /// ログファイル名の先頭に付与する接頭辞を設定します。
        /// </summary>
        /// <param name="prefix">ファイル名に使用可能な接頭辞。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="prefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="prefix"/> が空・空白または不正な文字を含む場合。</exception>
        public RollingFileLoggerOptions WithFileNamePrefix(string prefix)
        {
            LogFileRetention.ValidateFileNamePrefix(prefix, nameof(prefix));

            FileNamePrefix = prefix;
            return this;
        }

        /// <summary>
        /// 時刻取得に使用する <see cref="System.TimeProvider"/> を設定します。
        /// </summary>
        /// <param name="timeProvider">使用するタイムプロバイダ。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> が <see langword="null"/> の場合。</exception>
        public RollingFileLoggerOptions WithTimeProvider(TimeProvider timeProvider)
        {
            TimeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        /// <summary>
        /// 内部の ZLogger ローリングファイルオプションをカスタマイズするコールバックを追加します。
        /// </summary>
        /// <param name="configure">ZLogger オプションを構成するアクション。</param>
        /// <returns>この <see cref="RollingFileLoggerOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> が <see langword="null"/> の場合。</exception>
        public RollingFileLoggerOptions WithZLogger(Action<ZLoggerRollingFileOptions> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            ConfigureZLogger += configure;
            return this;
        }

        internal void Validate(bool allowEmptyDirectory)
        {
            if (LogDirectory is null)
            {
                if (!allowEmptyDirectory)
                {
                    throw new ArgumentException("LogDirectory must not be empty or white space.", nameof(LogDirectory));
                }
            }
            else if (string.IsNullOrWhiteSpace(LogDirectory))
            {
                throw new ArgumentException("LogDirectory must not be empty or white space.", nameof(LogDirectory));
            }

            if (MaxTotalBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxTotalBytes),
                    MaxTotalBytes,
                    "MaxTotalBytes must be greater than zero."
                );
            }

            if (RollingSizeKB <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(RollingSizeKB),
                    RollingSizeKB,
                    "RollingSizeKB must be greater than zero."
                );
            }

            ValidateRollingInterval(RollingInterval, nameof(RollingInterval));
            LogFileRetention.ValidateFileNamePrefix(FileNamePrefix, nameof(FileNamePrefix));
        }

        private static void ValidateRollingInterval(RollingInterval interval, string paramName)
        {
            switch (interval)
            {
                case RollingInterval.Infinite:
                case RollingInterval.Year:
                case RollingInterval.Month:
                case RollingInterval.Day:
                case RollingInterval.Hour:
                    return;
                default:
                    throw new ArgumentOutOfRangeException(
                        paramName,
                        interval,
                        "RollingInterval must be a defined value."
                    );
            }
        }
    }
}
