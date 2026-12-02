namespace SceneScope.Navigation
{
    public sealed class ScreenCreationContext
    {
        internal ScreenCreationContext(ScreenLifetime lifetime) => Lifetime = lifetime;

        public ScreenLifetime Lifetime { get; }
    }

    public sealed class ScreenInitializationContext
    {
        internal ScreenInitializationContext(ScreenLifetime lifetime) => Lifetime = lifetime;

        public ScreenLifetime Lifetime { get; }
    }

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
        internal ScreenActivityContext(IScreenNavigation navigation, bool isFirstActivation)
        {
            Navigation = navigation;
            IsFirstActivation = isFirstActivation;
        }

        public IScreenNavigation Navigation { get; }

        public bool IsFirstActivation { get; }
    }

    public sealed class ScreenActivityContext<TResult> : ScreenActivityContext
    {
        internal ScreenActivityContext(IScreenNavigation navigation, bool isFirstActivation, ScreenCall<TResult> call)
            : base(navigation, isFirstActivation) => Call = call;

        public ScreenCall<TResult> Call { get; }
    }

    public sealed class ScreenCall<TResult>
    {
        private readonly ICallControl _control;

        internal ScreenCall(ICallControl control) => _control = control;

        public bool IsCompleted => _control.IsCompleted;

        public void Complete(TResult result) => _control.Complete(result);

        public void Dismiss() => _control.Dismiss();
    }

    internal interface ICallControl
    {
        bool IsCompleted { get; }

        void Complete(object? result);

        void Dismiss();
    }
}
