using System.Threading;
using System.Threading.Tasks;
using LitMotion;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// 特定の <see cref="UnityEngine.Object"/> に対して複数のモーション制御を Fluent に連ねるための値型スコープ。
    /// </summary>
    public readonly struct MotionTargetScope
    {
        private readonly MotionRegistry _registry;
        private readonly UnityEngine.Object _target;

        internal MotionTargetScope(MotionRegistry registry, UnityEngine.Object target)
        {
            _registry = registry;
            _target = target;
        }

        /// <summary>
        /// 指定プロパティのアクティブモーションをキャンセルし、このスコープを返す。
        /// </summary>
        public MotionTargetScope Cancel(MotionProperty property)
        {
            _registry.Cancel(_target, property);
            return this;
        }

        /// <summary>
        /// 指定プロパティのアクティブモーションを完了させ、このスコープを返す。
        /// </summary>
        public MotionTargetScope Complete(MotionProperty property)
        {
            _registry.Complete(_target, property);
            return this;
        }

        /// <summary>
        /// この対象に登録されている全アクティブモーションをキャンセルし、このスコープを返す。
        /// </summary>
        public MotionTargetScope CancelAll()
        {
            _registry.CancelAll(_target);
            return this;
        }

        /// <summary>
        /// この対象に登録されている全アクティブモーションを完了させ、このスコープを返す。
        /// </summary>
        public MotionTargetScope CompleteAll()
        {
            _registry.CompleteAll(_target);
            return this;
        }

        /// <summary>
        /// 指定プロパティにアクティブなモーションが登録されているかどうかを返す。
        /// </summary>
        public bool IsActive(MotionProperty property)
        {
            return _registry.IsActive(_target, property);
        }

        /// <summary>
        /// 指定プロパティのアクティブなモーションハンドルを取得する。
        /// </summary>
        public bool TryGet(MotionProperty property, out MotionHandle handle)
        {
            return _registry.TryGet(_target, property, out handle);
        }

        /// <summary>
        /// 指定プロパティのアクティブモーションの終了を <see cref="ValueTask"/> で待機する。
        /// </summary>
        public ValueTask WaitAsync(MotionProperty property, CancellationToken cancellationToken = default)
        {
            return _registry.WaitAsync(_target, property, cancellationToken);
        }

        /// <summary>
        /// この対象に登録されている全アクティブモーションの終了を <see cref="ValueTask"/> で待機する。
        /// </summary>
        public ValueTask WaitAllAsync(CancellationToken cancellationToken = default)
        {
            return _registry.WaitAllAsync(_target, cancellationToken);
        }
    }
}
