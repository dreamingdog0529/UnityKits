using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>戻る入力への画面の答え</summary>
    public enum ScreenBackInputResult
    {
        /// <summary>既定の動きにする。Navigator が1つ戻る</summary>
        GoBack,

        /// <summary>画面が入力を使った。遷移は起きない</summary>
        Consumed,
    }

    /// <summary>
    /// 戻る入力への答えを変える画面が、ライフサイクルの契約とは別に実装する任意の契約。
    /// 実装しない画面は <see cref="ScreenBackInputResult.GoBack"/> と同じ扱いになる。
    /// 聞かれるのは今一番手前にある画面だけで、<see cref="IScreenNavigator.TryHandleBackInputAsync"/>
    /// が Navigator 自身の戻る動作より先に聞く
    /// </summary>
    public interface IScreenBackInputHandler
    {
        UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }
}
