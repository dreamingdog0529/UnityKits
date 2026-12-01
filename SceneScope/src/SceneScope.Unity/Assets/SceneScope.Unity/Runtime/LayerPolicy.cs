using System;

namespace SceneScope
{
    public readonly struct LayerPolicy : IEquatable<LayerPolicy>
    {
        public PushBehavior PushBehavior { get; }

        /// <summary>
        /// true のとき、Pop でこのレイヤーのスタックから外れたエントリはアンロードされず、
        /// そのレイヤーの保持エントリとしてロードされたまま残ります。同じシーンをその
        /// レイヤーにもう一度 Push すると、2つ目を読み込む代わりに保持エントリを使い回します。
        /// ResetTo や ClearHistory では保持エントリもアンロードされます。false のときは、
        /// Pop で外れたエントリは必ずアンロードされます。
        /// </summary>
        public bool PreserveOnPopDefault { get; }

        public LayerPolicy(PushBehavior pushBehavior, bool preserveOnPopDefault)
        {
            PushBehavior = pushBehavior;
            PreserveOnPopDefault = preserveOnPopDefault;
        }

        public bool Equals(LayerPolicy other) =>
            PushBehavior == other.PushBehavior
            && PreserveOnPopDefault == other.PreserveOnPopDefault;

        public override bool Equals(object obj) => obj is LayerPolicy other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PushBehavior, PreserveOnPopDefault);
    }
}
