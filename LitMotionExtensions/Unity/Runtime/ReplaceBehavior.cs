namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// 前回モーションを置き換える際の終了方法。
    /// </summary>
    public enum ReplaceBehavior
    {
        /// <summary>
        /// 前回モーションを現在位置で同期的にキャンセルする。
        /// </summary>
        Cancel = 0,

        /// <summary>
        /// 前回モーションを最終状態へ同期的に完了させる。
        /// </summary>
        Complete = 1,
    }
}
