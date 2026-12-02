namespace SceneScope.Navigation
{
    /// <summary>画面インスタンスの生成時にファクトリへ渡る情報</summary>
    public sealed class ScreenCreationContext
    {
        internal ScreenCreationContext(ScreenLifetime lifetime) => Lifetime = lifetime;

        /// <summary>このインスタンスが所有するリソースの置き場。初期化時にも同じものが渡る</summary>
        public ScreenLifetime Lifetime { get; }
    }

    /// <summary><see cref="IScreenLifecycleHandler.InitializeAsync"/> へ渡る情報</summary>
    public sealed class ScreenInitializationContext
    {
        internal ScreenInitializationContext(ScreenLifetime lifetime) => Lifetime = lifetime;

        /// <summary>このインスタンスが所有するリソースの置き場</summary>
        public ScreenLifetime Lifetime { get; }
    }

    /// <summary><see cref="IScreenLifecycleHandler{TRoute}.PrepareAsync"/> が呼ばれる理由</summary>
    public enum ScreenPreparationReason
    {
        /// <summary>新しい訪問として前面に出る</summary>
        NewEntry,

        /// <summary>履歴を戻って、解放済みの画面が再構築される</summary>
        HistoryReturn,

        /// <summary>同じルートのままインスタンスが作り直される</summary>
        Reload,
    }

    /// <summary>Prepare へ渡る情報</summary>
    public sealed class ScreenPreparationContext
    {
        internal ScreenPreparationContext(object? savedState, ScreenPreparationReason reason)
        {
            SavedState = savedState;
            Reason = reason;
        }

        /// <summary>
        /// この訪問を離れたときに <see cref="IScreenStateCapture"/> で覚えた状態。
        /// 値があるのは再構築を伴う戻りで準備し直されるときだけで、Reload は状態を
        /// 引き継がないので null
        /// </summary>
        public object? SavedState { get; }

        public ScreenPreparationReason Reason { get; }
    }

    /// <summary>Activate へ渡る情報。前面期間が終わったら使い続けない</summary>
    public class ScreenActivityContext
    {
        internal ScreenActivityContext(IScreenNavigation navigation, bool isFirstActivation)
        {
            Navigation = navigation;
            IsFirstActivation = isFirstActivation;
        }

        /// <summary>この画面から遷移するための受け口</summary>
        public IScreenNavigation Navigation { get; }

        /// <summary>この訪問で最初の前面期間かどうか</summary>
        public bool IsFirstActivation { get; }
    }

    /// <summary>結果を返す画面の Activate へ渡る情報</summary>
    public sealed class ScreenActivityContext<TResult> : ScreenActivityContext
    {
        internal ScreenActivityContext(IScreenNavigation navigation, bool isFirstActivation, ScreenCall<TResult> call)
            : base(navigation, isFirstActivation) => Call = call;

        /// <summary>呼び出し側への結果の提出口</summary>
        public ScreenCall<TResult> Call { get; }
    }

    /// <summary>結果を返す画面から、呼び出し側へ答えるための提出口</summary>
    public sealed class ScreenCall<TResult>
    {
        private readonly ICallControl _control;

        internal ScreenCall(ICallControl control) => _control = control;

        /// <summary>結果の提出か却下が済んでいるかどうか</summary>
        public bool IsCompleted => _control.IsCompleted;

        /// <summary>
        /// 結果を提出して画面を閉じる。呼び出し側の再開が終わった後に、
        /// Invoke の待機がこの結果で完了する
        /// </summary>
        public void Complete(TResult result) => _control.Complete(result);

        /// <summary>
        /// 答えずに画面を閉じる。呼び出し側の待機はキャンセルになる。
        /// false のような値を答えたい場合は <see cref="Complete"/> を使う
        /// </summary>
        public void Dismiss() => _control.Dismiss();
    }

    /// <summary>Navigator と <see cref="ScreenCall{TResult}"/> の間の内部の受け口</summary>
    internal interface ICallControl
    {
        bool IsCompleted { get; }

        void Complete(object? result);

        void Dismiss();
    }
}
