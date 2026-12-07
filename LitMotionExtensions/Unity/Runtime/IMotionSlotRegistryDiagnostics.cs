namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// Debug アダプタ等からレジストリの状態観測と一括操作を行うための Pure C# 診断契約。
    /// </summary>
    public interface IMotionSlotRegistryDiagnostics
    {
        /// <summary>
        /// 現在保持されているエントリ数（未回収の非アクティブエントリを含む）。
        /// </summary>
        int EntryCount { get; }

        /// <summary>
        /// 現在アクティブなエントリ数。
        /// </summary>
        int ActiveEntryCount { get; }

        /// <summary>
        /// 次回自動回収（Sweep）を行うしきい値。
        /// </summary>
        int SweepThreshold { get; }

        /// <summary>
        /// 許容する再入の最大深さ。
        /// </summary>
        int MaxReentrancyDepth { get; }

        /// <summary>
        /// 累計登録回数。
        /// </summary>
        long TotalRegisteredCount { get; }

        /// <summary>
        /// 累計置換回数。
        /// </summary>
        long TotalReplacedCount { get; }

        /// <summary>
        /// 累計キャンセル回数。
        /// </summary>
        long TotalCanceledCount { get; }

        /// <summary>
        /// 累計完了回数。
        /// </summary>
        long TotalCompletedCount { get; }

        /// <summary>
        /// 非アクティブなエントリを即時回収し、回収した件数を返す。
        /// </summary>
        int Sweep();

        /// <summary>
        /// 登録中の全アクティブモーションをキャンセルし、停止した件数を返す。
        /// </summary>
        int CancelAll();

        /// <summary>
        /// 登録中の全アクティブモーションを完了させ、停止した件数を返す。
        /// </summary>
        int CompleteAll();
    }
}
