namespace SceneScope
{
    /// <summary>そのレイヤーへ Push したときに、今一番上にあるエントリをどう扱うかです。</summary>
    public enum PushBehavior
    {
        /// <summary>Push のときに、同じレイヤーの今一番上のものをアンロードします（<see cref="SceneLayer.Screen"/> の既定です）。</summary>
        Replace,

        /// <summary>
        /// Push のときに何もアンロードしません。下のシーンはロードされたまま下に重なります
        /// （<see cref="SceneLayer.Overlay"/> の既定です）。
        /// </summary>
        Stack,
    }
}
