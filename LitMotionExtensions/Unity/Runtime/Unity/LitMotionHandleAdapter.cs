using LitMotion;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// LitMotion の <see cref="MotionHandle"/> を <see cref="IMotionHandleAdapter{THandle}"/> へ接続する構造体アダプタ。
    /// </summary>
    public readonly struct LitMotionHandleAdapter : IMotionHandleAdapter<MotionHandle>
    {
        /// <inheritdoc />
        public bool IsActive(MotionHandle handle)
        {
            return handle.IsActive();
        }

        /// <inheritdoc />
        public void Cancel(MotionHandle handle)
        {
            handle.Cancel();
        }

        /// <inheritdoc />
        public void Complete(MotionHandle handle)
        {
            handle.Complete();
        }
    }
}
