#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>
    /// 画面の物理的な表示を担う接合面。コアは表示状態の切り替えだけを要求し、
    /// 実際の描画やアニメーションは実装側に任せる
    /// </summary>
    public interface IScreenPresentation
    {
        /// <summary>画面を表示する。前面に出る場合と、下の画面として姿を現す場合の両方で呼ばれる</summary>
        UniTask ShowAsync(CancellationToken cancellationToken);

        /// <summary>画面を隠す</summary>
        UniTask HideAsync(CancellationToken cancellationToken);

        /// <summary>
        /// 入力境界のオンオフ。下の画面の表示が保たれたまま覆われたときにオンになり、
        /// その画面への入力を背後の表示物から切り離すために使う
        /// </summary>
        void SetInputBoundary(bool isBlocked);
    }
}
