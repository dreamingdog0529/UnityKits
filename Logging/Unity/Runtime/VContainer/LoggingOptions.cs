using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>
    /// VContainer へのロギング登録を構成するためのオプション。
    /// </summary>
    public sealed class LoggingOptions
    {
        private readonly Dictionary<string, LogLevel> _categoryLevels = new(StringComparer.Ordinal);

        /// <summary>
        /// グローバルの最小ログレベルを取得または設定します。既定値は <see cref="LogLevel.Trace"/> です。
        /// </summary>
        public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;

        /// <summary>
        /// リングバッファの保持容量を取得または設定します。既定値は <see cref="LogBuffer.DefaultCapacity"/> です。
        /// </summary>
        public int BufferCapacity { get; set; } = LogBuffer.DefaultCapacity;

        /// <summary>
        /// ローリングファイル出力を有効にするかどうかを取得または設定します。既定値は <see langword="true"/> です。
        /// </summary>
        public bool EnableRollingFile { get; set; } = true;

        /// <summary>
        /// ローリングファイル出力の詳細オプションを取得します。
        /// </summary>
        public RollingFileLoggerOptions RollingFile { get; } = new();

        /// <summary>
        /// ログ記録およびローリングファイル名の日時取得に用いる <see cref="System.TimeProvider"/> を取得または設定します。
        /// </summary>
        public TimeProvider? TimeProvider { get; set; }

        /// <summary>
        /// <see cref="ILoggingBuilder"/> への追加構成デリゲートを取得または設定します。
        /// </summary>
        public Action<ILoggingBuilder>? ConfigureBuilder { get; set; }

        internal IReadOnlyDictionary<string, LogLevel> CategoryLevels => _categoryLevels;

        /// <summary>
        /// グローバルの最小ログレベルを設定します。
        /// </summary>
        /// <param name="minimumLevel">設定する最小ログレベル。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        public LoggingOptions WithMinimumLevel(LogLevel minimumLevel)
        {
            MinimumLevel = minimumLevel;
            return this;
        }

        /// <summary>
        /// 指定したカテゴリ接頭辞に対するログレベル上書きを設定します。
        /// </summary>
        /// <param name="categoryPrefix">カテゴリ接頭辞。</param>
        /// <param name="level">適用する最小ログレベル。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="categoryPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="categoryPrefix"/> が空文字または空白のみの場合。</exception>
        public LoggingOptions WithCategoryLevel(string categoryPrefix, LogLevel level)
        {
            if (categoryPrefix is null)
            {
                throw new ArgumentNullException(nameof(categoryPrefix));
            }

            if (string.IsNullOrWhiteSpace(categoryPrefix))
            {
                throw new ArgumentException(
                    "Category prefix must not be empty or white space.",
                    nameof(categoryPrefix)
                );
            }

            _categoryLevels[categoryPrefix] = level;
            return this;
        }

        /// <summary>
        /// リングバッファの保持容量を設定します。
        /// </summary>
        /// <param name="capacity">1 以上の保持容量。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> が 0 以下の場合。</exception>
        public LoggingOptions WithBufferCapacity(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    capacity,
                    "BufferCapacity must be greater than zero."
                );
            }

            BufferCapacity = capacity;
            return this;
        }

        /// <summary>
        /// ローリングファイル出力を有効化し、設定を構成します。
        /// </summary>
        /// <param name="configure">ローリングファイル設定を構成するアクション。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> が <see langword="null"/> の場合。</exception>
        public LoggingOptions WithRollingFile(Action<RollingFileLoggerOptions> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            EnableRollingFile = true;
            configure(RollingFile);
            return this;
        }

        /// <summary>
        /// ローリングファイル出力を無効化します。
        /// </summary>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        public LoggingOptions WithoutRollingFile()
        {
            EnableRollingFile = false;
            return this;
        }

        /// <summary>
        /// 日時取得に用いる <see cref="System.TimeProvider"/> を設定します。
        /// </summary>
        /// <param name="timeProvider">使用する <see cref="System.TimeProvider"/>。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> が <see langword="null"/> の場合。</exception>
        public LoggingOptions WithTimeProvider(TimeProvider timeProvider)
        {
            TimeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        /// <summary>
        /// <see cref="ILoggingBuilder"/> への追加構成アクションを登録します。
        /// </summary>
        /// <param name="configure">追加構成アクション。</param>
        /// <returns>この <see cref="LoggingOptions"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> が <see langword="null"/> の場合。</exception>
        public LoggingOptions WithBuilder(Action<ILoggingBuilder> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            ConfigureBuilder += configure;
            return this;
        }
    }
}
