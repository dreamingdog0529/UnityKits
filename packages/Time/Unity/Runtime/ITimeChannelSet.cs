using System.ComponentModel;

namespace UnityKits.Time
{
    /// <summary>
    /// ソースジェネレータが生成するチャネル階層セットが実装する内部契約インターフェース。
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITimeChannelSet
    {
        /// <summary>
        /// 階層のルートとなるチャネル配列を返す。
        /// </summary>
        /// <returns>ルートチャネルの配列。</returns>
        TimeChannel[] GetRootChannels();
    }
}
