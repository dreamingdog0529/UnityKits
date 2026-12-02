using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation
{
    [Flags]
    public enum RouteEntryOperations
    {
        None = 0,
        Push = 1,
        Replace = 2,
        Reset = 4,
        Invoke = 8,
    }

    public enum ScreenInstancePolicy
    {
        Single,

        Multiple,
    }

    public enum LowerPresentationPolicy
    {
        Preserve,

        HideAndRetain,

        HideAndRelease,
    }

    public abstract class ScreenDefinition
    {
        public abstract Type RouteType { get; }

        public virtual RouteEntryOperations Operations => RouteEntryOperations.Push | RouteEntryOperations.Replace | RouteEntryOperations.Reset | RouteEntryOperations.Invoke;

        public virtual LowerPresentationPolicy LowerPolicy => LowerPresentationPolicy.Preserve;

        public virtual ScreenInstancePolicy InstancePolicy => ScreenInstancePolicy.Single;

        internal bool IsResultRoute
        {
            get
            {
                for (var type = RouteType; type != null; type = type.BaseType)
                {
                    if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Route<>))
                        return true;
                }

                return false;
            }
        }

        protected internal abstract UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken);
    }

    public sealed class CreatedScreen
    {
        private readonly Action? _teardown;
        private bool _tornDown;

        private CreatedScreen(IScreenHandler handler, IScreenPresentation? presentation, Action? teardown)
        {
            Handler = handler;
            Presentation = presentation;
            _teardown = teardown;
        }

        internal IScreenHandler Handler { get; }

        public IScreenPresentation? Presentation { get; }

        public static CreatedScreen Create<TRoute>(IScreenLifecycleHandler<TRoute> handler, IScreenPresentation? presentation = null, Action? teardown = null)
            where TRoute : Route
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new CreatedScreen(new ScreenHandlerAdapter<TRoute>(handler), presentation, teardown);
        }

        public static CreatedScreen Create<TRoute, TResult>(IScreenLifecycleHandler<TRoute, TResult> handler, IScreenPresentation? presentation = null, Action? teardown = null)
            where TRoute : Route<TResult>
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new CreatedScreen(new ScreenHandlerAdapter<TRoute, TResult>(handler), presentation, teardown);
        }

        internal void Teardown()
        {
            if (_tornDown)
                return;
            _tornDown = true;
            _teardown?.Invoke();
        }

        private sealed class ScreenHandlerAdapter<TRoute> : IScreenHandler
            where TRoute : Route
        {
            private readonly IScreenLifecycleHandler<TRoute> _handler;

            public ScreenHandlerAdapter(IScreenLifecycleHandler<TRoute> handler) => _handler = handler;

            public UniTask InitializeAsync(CancellationToken cancellationToken) => _handler.InitializeAsync(cancellationToken);

            public UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken) => _handler.PrepareAsync((TRoute)route, context, cancellationToken);

            public UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken) => _handler.ActivateAsync((TRoute)route, context, cancellationToken);

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => _handler.DeactivateAsync(cancellationToken);

            public UniTask TerminateAsync(CancellationToken cancellationToken) => _handler.TerminateAsync(cancellationToken);

            public object? CaptureState() => (_handler as IScreenStateCapture)?.CaptureState();

            public UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => _handler is IScreenBackInputHandler backInputHandler ? backInputHandler.HandleBackInputAsync(cancellationToken) : UniTask.FromResult(BackInputResult.GoBack);
        }

        private sealed class ScreenHandlerAdapter<TRoute, TResult> : IScreenHandler
            where TRoute : Route<TResult>
        {
            private readonly IScreenLifecycleHandler<TRoute, TResult> _handler;

            public ScreenHandlerAdapter(IScreenLifecycleHandler<TRoute, TResult> handler) => _handler = handler;

            public UniTask InitializeAsync(CancellationToken cancellationToken) => _handler.InitializeAsync(cancellationToken);

            public UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken) => _handler.PrepareAsync((TRoute)route, context, cancellationToken);

            public UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken) => _handler.ActivateAsync((TRoute)route, (ScreenActivityContext<TResult>)context, cancellationToken);

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => _handler.DeactivateAsync(cancellationToken);

            public UniTask TerminateAsync(CancellationToken cancellationToken) => _handler.TerminateAsync(cancellationToken);

            public object? CaptureState() => (_handler as IScreenStateCapture)?.CaptureState();

            public UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => _handler is IScreenBackInputHandler backInputHandler ? backInputHandler.HandleBackInputAsync(cancellationToken) : UniTask.FromResult(BackInputResult.GoBack);
        }
    }

    internal interface IScreenHandler
    {
        UniTask InitializeAsync(CancellationToken cancellationToken);

        UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken);

        UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken);

        UniTask DeactivateAsync(CancellationToken cancellationToken);

        UniTask TerminateAsync(CancellationToken cancellationToken);

        object? CaptureState();

        UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }
}
