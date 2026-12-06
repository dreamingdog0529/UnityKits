using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    public abstract class Screen
    {
        private IScreenNavigator? _navigator;

        public virtual LowerScreenPolicy LowerScreenPolicy => LowerScreenPolicy.KeepVisible;

        protected IScreenNavigator Navigator => _navigator ?? throw new InvalidOperationException("The screen is not bound to a navigator.");

        public virtual UniTask OnActivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask OnDeactivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask OnExitAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) => UniTask.FromResult(BackHandling.Propagate);

        protected internal virtual object? CaptureState() => null;

        internal virtual void Bind(IScreenNavigator navigator, ScreenRoute route, ICallControl? callControl)
        {
            _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        }

        internal virtual UniTask EnterInternalAsync(ScreenRoute route, ScreenEnterContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;
    }

    public abstract class Screen<TRoute> : Screen
        where TRoute : ScreenRoute
    {
        private TRoute? _route;

        protected TRoute Route => _route ?? throw new InvalidOperationException("The screen is not bound to a route.");

        public virtual UniTask OnEnterAsync(TRoute route, ScreenEnterContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        internal override void Bind(IScreenNavigator navigator, ScreenRoute route, ICallControl? callControl)
        {
            base.Bind(navigator, route, callControl);
            _route = (TRoute)route;
        }

        internal sealed override UniTask EnterInternalAsync(ScreenRoute route, ScreenEnterContext context, CancellationToken cancellationToken) => OnEnterAsync((TRoute)route, context, cancellationToken);
    }

    public abstract class Screen<TRoute, TResult> : Screen<TRoute>
        where TRoute : ScreenRoute<TResult>
    {
        private ICallControl? _callControl;

        protected bool IsCompleted => _callControl is { IsCompleted: true };

        protected void Complete(TResult result)
        {
            if (_callControl is null)
                throw new InvalidOperationException("The screen is not bound to an active call.");

            _callControl.Complete(result);
        }

        protected void Dismiss()
        {
            if (_callControl is null)
                throw new InvalidOperationException("The screen is not bound to an active call.");

            _callControl.Dismiss();
        }

        internal override void Bind(IScreenNavigator navigator, ScreenRoute route, ICallControl? callControl)
        {
            base.Bind(navigator, route, callControl);
            _callControl = callControl;
        }
    }

    internal interface ICallControl
    {
        bool IsCompleted { get; }

        void Complete(object? result);

        void Dismiss();
    }
}
