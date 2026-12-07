namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// 任意のモーションハンドル型を Pure C# コアから操作するための構造体アダプタ契約。
    /// </summary>
    /// <typeparam name="THandle">モーションハンドルの型。</typeparam>
    public interface IMotionHandleAdapter<in THandle>
    {
        /// <summary>
        /// 指定したハンドルがアクティブかどうかを返す。
        /// </summary>
        bool IsActive(THandle handle);

        /// <summary>
        /// 指定したハンドルを同期的にキャンセルする。
        /// </summary>
        void Cancel(THandle handle);

        /// <summary>
        /// 指定したハンドルを同期的に完了させる。
        /// </summary>
        void Complete(THandle handle);
    }
}
