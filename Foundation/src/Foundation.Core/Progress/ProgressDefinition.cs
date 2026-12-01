using System;

namespace Foundation.Progress
{
    /// <summary>
    /// 型付きの進捗値を 0 から 1 の割合へ変換する定義。
    /// 進捗を出す側は自分の都合のよい型（件数やバイト数など）で報告し、
    /// それを割合としてどう読むかは、表示側がこの定義で決める。
    /// </summary>
    /// <typeparam name="TValue">進捗を出す側が報告する値の型。</typeparam>
    public sealed class ProgressDefinition<TValue>
    {
        private readonly Func<TValue, float> _projector;

        /// <param name="projector">報告値を 0 から 1 の割合へ変換する関数。</param>
        public ProgressDefinition(Func<TValue, float> projector)
        {
            Throw.IfArgumentNull(projector);
            _projector = projector;
        }

        /// <summary>
        /// 報告値を割合へ変換する。結果は 0 から 1 の範囲に収める
        /// （NaN は 0 として扱う）。変換の側で範囲を守るのがこの定義の役目なので、
        /// ここでは例外を投げない。
        /// </summary>
        public float Project(TValue value)
        {
            float fraction = _projector(value);
            if (float.IsNaN(fraction) || fraction < 0f)
            {
                return 0f;
            }

            if (fraction > 1f)
            {
                return 1f;
            }

            return fraction;
        }
    }
}
