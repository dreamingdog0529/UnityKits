using System;
using LitMotion;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// 開始済みの <see cref="MotionHandle"/> に対して前回モーションの置き換えを提供する拡張メソッド群。
    /// </summary>
    public static class ReplacePreviousExtensions
    {
        /// <summary>
        /// 同一の対象とプロパティに登録されている前回のモーションを同期的にキャンセルし、
        /// このハンドルを最新のモーションとして登録する。
        /// </summary>
        /// <param name="handle">登録するモーションのハンドル。</param>
        /// <param name="target">モーションの対象となる Unity オブジェクト。</param>
        /// <param name="property">モーションが操作するプロパティの識別子。</param>
        /// <returns>引数で受け取ったモーションハンドル。</returns>
        /// <remarks>
        /// 相対モーションは置き換えの対象にしない。相対的な変化を重ねるモーションでは本メソッドを呼ばず、LitMotion をそのまま使用する。
        /// <c>WithBindOnSchedule(true)</c> を併用した場合、新しいモーションの初期値が即時適用された後に前回モーションの <c>OnCancel</c> が呼ばれる。
        /// <paramref name="target"/> が破棄済みの場合、または <paramref name="handle"/> がすでに非アクティブな場合は、既存の登録エントリをキャンセルして削除し、新しいハンドルは登録しない。
        /// 同一のハンドルを同じ対象とプロパティへ再度渡した場合は何もしない。
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="target"/> が null の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="property"/> が既定値の場合。</exception>
        /// <exception cref="InvalidOperationException">キャンセル時のコールバックからの再入呼び出しが上限を超えた場合。</exception>
        public static MotionHandle ReplacePrevious(this MotionHandle handle, UnityEngine.Object target, MotionProperty property)
        {
            ReplacePreviousRegistry.Claim(target, property, handle);
            return handle;
        }
    }
}
