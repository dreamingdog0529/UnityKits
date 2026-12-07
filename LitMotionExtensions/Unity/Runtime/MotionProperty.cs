using System;
using System.Collections.Concurrent;
using System.Threading;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// モーションが操作する対象プロパティを表す値型の識別子。
    /// </summary>
    public readonly struct MotionProperty : IEquatable<MotionProperty>
    {
        // Domain Reload Disabled 環境では利用側が static readonly フィールドに保持する識別子が再初期化されないため、
        // 採番カウンタと名前テーブルはプレイモード遷移時にリセットしない。
        private static int _nextId;
        private static readonly ConcurrentDictionary<int, string> _names = new();

        private readonly int _id;

        /// <summary>
        /// ワールド座標の位置プロパティ。
        /// </summary>
        public static MotionProperty Position { get; } = Create(nameof(Position));

        /// <summary>
        /// ローカル座標の位置プロパティ。
        /// </summary>
        public static MotionProperty LocalPosition { get; } = Create(nameof(LocalPosition));

        /// <summary>
        /// ワールド空間の回転プロパティ。
        /// </summary>
        public static MotionProperty Rotation { get; } = Create(nameof(Rotation));

        /// <summary>
        /// ローカル空間の回転プロパティ。
        /// </summary>
        public static MotionProperty LocalRotation { get; } = Create(nameof(LocalRotation));

        /// <summary>
        /// ローカルスケールのプロパティ。
        /// </summary>
        public static MotionProperty LocalScale { get; } = Create(nameof(LocalScale));

        /// <summary>
        /// RectTransform のアンカー位置プロパティ。
        /// </summary>
        public static MotionProperty AnchoredPosition { get; } = Create(nameof(AnchoredPosition));

        /// <summary>
        /// RectTransform のサイズ差分プロパティ。
        /// </summary>
        public static MotionProperty SizeDelta { get; } = Create(nameof(SizeDelta));

        /// <summary>
        /// 透明度のプロパティ。
        /// </summary>
        public static MotionProperty Alpha { get; } = Create(nameof(Alpha));

        /// <summary>
        /// 色（Color）のプロパティ。
        /// </summary>
        public static MotionProperty Color { get; } = Create(nameof(Color));

        /// <summary>
        /// ゲージや Image.fillAmount 等の進捗率プロパティ。
        /// </summary>
        public static MotionProperty FillAmount { get; } = Create(nameof(FillAmount));

        /// <summary>
        /// 既定値（未初期化）ではなく有効な識別子かどうか。
        /// </summary>
        public bool IsValid => _id != 0;

        private MotionProperty(int id)
        {
            _id = id;
        }

        /// <summary>
        /// 一意な識別子を持つ新しい <see cref="MotionProperty"/> を生成する。
        /// 呼び出し側は静的読み取り専用フィールドに保持して使い回す。
        /// </summary>
        /// <param name="name">デバッグ表示に使う任意の名前。</param>
        /// <returns>他の識別子と衝突しない新しいプロパティ識別子。</returns>
        public static MotionProperty Create(string? name = null)
        {
            int id = Interlocked.Increment(ref _nextId);
            if (!string.IsNullOrWhiteSpace(name))
            {
                _names[id] = name!;
            }

            return new MotionProperty(id);
        }

        /// <inheritdoc />
        public bool Equals(MotionProperty other)
        {
            return _id == other._id;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is MotionProperty other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return _id;
        }

        /// <inheritdoc />
        public override string ToString()
        {
            if (_id == 0)
            {
                return "MotionProperty(default)";
            }

            if (_names.TryGetValue(_id, out string? name))
            {
                return name;
            }

            return $"MotionProperty({_id})";
        }

        public static bool operator ==(MotionProperty left, MotionProperty right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(MotionProperty left, MotionProperty right)
        {
            return !left.Equals(right);
        }
    }
}
