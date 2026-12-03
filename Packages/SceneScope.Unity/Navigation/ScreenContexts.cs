namespace UnityKits.SceneScope.Navigation
{
    public enum ScreenPreparationReason
    {
        NewEntry,

        HistoryReturn,

        Reload,
    }

    public sealed class ScreenPreparationContext
    {
        internal ScreenPreparationContext(object? savedState, ScreenPreparationReason reason)
        {
            SavedState = savedState;
            Reason = reason;
        }

        public object? SavedState { get; }

        public ScreenPreparationReason Reason { get; }
    }

    public class ScreenActivityContext
    {
        internal ScreenActivityContext(IScreenNavigator navigation, bool isFirstActivation)
        {
            Navigation = navigation;
            IsFirstActivation = isFirstActivation;
        }

        public IScreenNavigator Navigation { get; }

        public bool IsFirstActivation { get; }
    }

    public sealed class ScreenActivityContext<TResult> : ScreenActivityContext
    {
        internal ScreenActivityContext(IScreenNavigator navigation, bool isFirstActivation, ScreenCall<TResult> call)
            : base(navigation, isFirstActivation) => Call = call;

        public ScreenCall<TResult> Call { get; }
    }

    public sealed class ScreenCall<TResult>
    {
        private readonly ICallControl _control;

        internal ScreenCall(ICallControl control) => _control = control;

        public bool IsCompleted => _control.IsCompleted;

        public void Complete(TResult result) => _control.Complete(result);

        public void DismissWithoutResult() => _control.DismissWithoutResult();
    }

    internal interface ICallControl
    {
        bool IsCompleted { get; }

        void Complete(object? result);

        void DismissWithoutResult();
    }
}
