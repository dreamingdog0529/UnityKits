using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// スライダーのようなコントロール向けの、両端を含む数値範囲と任意のステップ増分を定義する。
    /// </summary>
    public sealed class SignalRange : IEquatable<SignalRange>
    {
        /// <summary>
        /// 指定した境界と任意のステップで <see cref="SignalRange"/> の新しいインスタンスを初期化する。
        /// </summary>
        public SignalRange(double min, double max, double? step = null)
        {
            if (double.IsNaN(min) || double.IsInfinity(min))
            {
                throw new ArgumentOutOfRangeException(nameof(min), "Minimum must be a finite number.");
            }

            if (double.IsNaN(max) || double.IsInfinity(max))
            {
                throw new ArgumentOutOfRangeException(nameof(max), "Maximum must be a finite number.");
            }

            if (min > max)
            {
                throw new ArgumentException("Minimum must not exceed maximum.", nameof(min));
            }

            if (step.HasValue && (double.IsNaN(step.Value) || double.IsInfinity(step.Value) || step.Value <= 0))
            {
                throw new ArgumentOutOfRangeException(nameof(step), "Step must be a positive finite number.");
            }

            Min = min;
            Max = max;
            Step = step;
        }

        /// <summary>範囲に含まれる最小値を取得する。</summary>
        public double Min { get; }

        /// <summary>範囲に含まれる最大値を取得する。</summary>
        public double Max { get; }

        /// <summary>任意の正のステップ増分を取得する。</summary>
        public double? Step { get; }

        /// <summary>数値の <see cref="SignalValue"/> をこの範囲に対して検証し、正規化する。</summary>
        public bool TryNormalize(SignalValue value, out double normalized, out string error)
        {
            normalized = 0;
            error = string.Empty;

            if (!value.TryGetDouble(out var number))
            {
                error = "Value must be a finite number.";
                return false;
            }

            if (number < Min || number > Max)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Value must be between {0} and {1}: {2}",
                    Min,
                    Max,
                    number
                );
                return false;
            }

            if (Step.HasValue)
            {
                var steps = Math.Round((number - Min) / Step.Value, MidpointRounding.AwayFromZero);
                number = Min + (steps * Step.Value);
                if (number > Max)
                {
                    number = Max;
                }
            }

            normalized = number == 0.0 ? 0.0 : number;
            return true;
        }

        /// <inheritdoc />
        public bool Equals(SignalRange? other)
        {
            if (other is null)
            {
                return false;
            }

            return Min.Equals(other.Min) && Max.Equals(other.Max) && Nullable.Equals(Step, other.Step);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as SignalRange);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Min, Max, Step);
    }

    /// <summary>
    /// 選択のようなコントロール向けの、一意な選択肢識別子の順序付き集合を定義する。
    /// </summary>
    public sealed class SignalOptions : IEquatable<SignalOptions>
    {
        private readonly string[] _items;

        /// <summary>
        /// 一意な選択肢文字列の空でないシーケンスから <see cref="SignalOptions"/> の新しいインスタンスを初期化する。
        /// </summary>
        public SignalOptions(IEnumerable<string> items)
        {
            if (items is null)
            {
                throw new ArgumentNullException(nameof(items));
            }

            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item))
                {
                    throw new ArgumentException("Options must contain non-empty strings.", nameof(items));
                }

                if (!seen.Add(item))
                {
                    throw new ArgumentException("Options must be unique: " + item, nameof(items));
                }

                list.Add(item);
            }

            if (list.Count == 0)
            {
                throw new ArgumentException("At least one option is required.", nameof(items));
            }

            _items = list.ToArray();
        }

        /// <summary>許可される選択肢識別子の順序付きリストを取得する。</summary>
        public IReadOnlyList<string> Items => _items;

        /// <summary><paramref name="value"/> が <see cref="Items"/> のいずれかに一致する文字列であることを検証する。</summary>
        public bool TryValidate(SignalValue value, out string option, out string error)
        {
            option = string.Empty;
            error = string.Empty;

            if (!value.TryGetString(out var candidate))
            {
                error = "Value must be an option id string.";
                return false;
            }

            for (var i = 0; i < _items.Length; i++)
            {
                if (string.Equals(_items[i], candidate, StringComparison.Ordinal))
                {
                    option = candidate;
                    return true;
                }
            }

            error = "Unknown option: " + candidate;
            return false;
        }

        /// <inheritdoc />
        public bool Equals(SignalOptions? other)
        {
            if (other is null || _items.Length != other._items.Length)
            {
                return false;
            }

            for (var i = 0; i < _items.Length; i++)
            {
                if (!string.Equals(_items[i], other._items[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as SignalOptions);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var hash = new HashCode();
            for (var i = 0; i < _items.Length; i++)
            {
                hash.Add(_items[i], StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }
}
