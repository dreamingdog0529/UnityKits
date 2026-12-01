#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    /// <summary>
    /// 出力するログレベルの実行時制御。全体の最小レベルとカテゴリ接頭辞ごとの上書きを持ち、
    /// ログ出力側のフィルタから都度参照されるため、実行中の変更が即座に反映される。
    /// </summary>
    public sealed class LogLevelController : IDisposable
    {
        private readonly ReactiveProperty<LogLevel> _minimumLevel;
        private readonly Dictionary<string, LogLevel> _categoryMinimumLevels = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        public LogLevelController(LogLevel minimumLevel = LogLevel.Trace)
        {
            _minimumLevel = new ReactiveProperty<LogLevel>(minimumLevel);
        }

        /// <summary>全体の最小レベル。変更は購読側へ流れる</summary>
        public ReadOnlyReactiveProperty<LogLevel> MinimumLevel => _minimumLevel;

        /// <summary>全体の最小レベルを変更する</summary>
        public void SetMinimumLevel(LogLevel level) => _minimumLevel.Value = level;

        /// <summary>
        /// カテゴリ接頭辞に対する最小レベルの上書きを設定する。level が null の場合は上書きを解除する。
        /// </summary>
        public void SetCategoryMinimumLevel(string categoryPrefix, LogLevel? level)
        {
            if (categoryPrefix is null)
                throw new ArgumentNullException(nameof(categoryPrefix));

            lock (_gate)
            {
                if (level.HasValue)
                {
                    _categoryMinimumLevels[categoryPrefix] = level.Value;
                }
                else
                {
                    _categoryMinimumLevels.Remove(categoryPrefix);
                }
            }
        }

        /// <summary>カテゴリに適用される最小レベル。最も長く一致する接頭辞の上書きが全体設定より優先される</summary>
        public LogLevel GetEffectiveMinimumLevel(string category)
        {
            var result = _minimumLevel.CurrentValue;
            var bestLength = -1;

            lock (_gate)
            {
                foreach (var pair in _categoryMinimumLevels)
                {
                    if (pair.Key.Length > bestLength && category.StartsWith(pair.Key, StringComparison.Ordinal))
                    {
                        bestLength = pair.Key.Length;
                        result = pair.Value;
                    }
                }
            }

            return result;
        }

        /// <summary>そのカテゴリ・レベルのログが出力対象かどうか</summary>
        public bool IsEnabled(string category, LogLevel level) => level != LogLevel.None && level >= GetEffectiveMinimumLevel(category ?? string.Empty);

        public void Dispose() => _minimumLevel.Dispose();
    }
}
