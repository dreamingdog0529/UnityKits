using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation
{
    public interface IScreenNavigator
    {
        int Depth { get; }

        bool CanGoBack { get; }

        ScreenRoute? Current { get; }

        IReadOnlyList<ScreenRoute> History { get; }

        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ResetToAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// 結果を返す画面を開く。await は呼ばれた画面が取り除かれ、呼び出し側が再びアクティブになった後に再開する。
        /// Complete を経ない閉鎖はすべて HasResult が false の値として届き、例外にはならない。
        /// OperationCanceledException になるのは、呼び出し側自身の cancellationToken が発火した場合だけであり、その場合も呼ばれた画面は閉じられる。
        /// </summary>
        UniTask<ScreenCallResult<TResult>> InvokeAndResumeAfterReactivationAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default);

        /// <summary>
        /// 結果を持たない画面を開く。await は呼ばれた画面が取り除かれ、呼び出し側が再びアクティブになった後に再開する。
        /// </summary>
        UniTask InvokeAndResumeAfterReactivationAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        UniTask ReloadAsync(CancellationToken cancellationToken = default);

        UniTask ShutdownAsync(CancellationToken cancellationToken = default);

        void EnqueuePush(ScreenRoute route);

        void EnqueueReplace(ScreenRoute route);

        void EnqueueResetTo(ScreenRoute route);

        void EnqueuePop();
    }
}
