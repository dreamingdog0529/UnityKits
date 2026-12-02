using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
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

        Modal,

        HideAndRetain,

        HideAndRelease,
    }

    public sealed class CreatedScreen
    {
        private CreatedScreen(IScreenHandler handler, IScreenPresentation? presentation)
        {
            Handler = handler;
            Presentation = presentation;
        }

        internal IScreenHandler Handler { get; }

        public IScreenPresentation? Presentation { get; }

        public static CreatedScreen Create<TRoute>(IScreenLifecycleHandler<TRoute> handler, IScreenPresentation? presentation = null)
            where TRoute : Route
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new CreatedScreen(new ScreenHandlerAdapter<TRoute>(handler), presentation);
        }

        public static CreatedScreen Create<TRoute, TResult>(IScreenLifecycleHandler<TRoute, TResult> handler, IScreenPresentation? presentation = null)
            where TRoute : Route<TResult>
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            return new CreatedScreen(new ScreenHandlerAdapter<TRoute, TResult>(handler), presentation);
        }
    }

    public sealed class ScreenCatalog
    {
        private readonly IReadOnlyDictionary<Type, ScreenDefinition> _definitions;

        private ScreenCatalog(IReadOnlyDictionary<Type, ScreenDefinition> definitions) => _definitions = definitions;

        public static ScreenCatalog Build(Action<ScreenCatalogBuilder> configure)
        {
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));

            var builder = new ScreenCatalogBuilder();
            configure(builder);
            return new ScreenCatalog(builder.Definitions);
        }

        internal bool TryGetDefinition(Type routeType, out ScreenDefinition definition) => _definitions.TryGetValue(routeType, out definition);
    }

    public sealed class ScreenCatalogBuilder
    {
        private readonly Dictionary<Type, ScreenDefinition> _definitions = new();

        internal IReadOnlyDictionary<Type, ScreenDefinition> Definitions => _definitions;

        public ScreenCatalogBuilder Register<TRoute>(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> factory)
            where TRoute : Route => Register<TRoute>(operations, lowerPolicy, ScreenInstancePolicy.Single, factory);

        public ScreenCatalogBuilder Register<TRoute>(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, ScreenInstancePolicy instancePolicy, Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> factory)
            where TRoute : Route
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            var routeType = typeof(TRoute);
            if (_definitions.ContainsKey(routeType))
            {
                throw new InvalidOperationException($"ルート {routeType.Name} は既に登録されている");
            }

            _definitions.Add(routeType, new ScreenDefinition(routeType, operations, lowerPolicy, instancePolicy, IsResultRoute(routeType), factory));
            return this;
        }

        private static bool IsResultRoute(Type routeType)
        {
            for (var type = routeType; type != null; type = type.BaseType)
            {
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Route<>))
                    return true;
            }

            return false;
        }
    }

    internal sealed class ScreenDefinition
    {
        public ScreenDefinition(Type routeType, RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, ScreenInstancePolicy instancePolicy, bool isResultRoute, Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> factory)
        {
            RouteType = routeType;
            Operations = operations;
            LowerPolicy = lowerPolicy;
            InstancePolicy = instancePolicy;
            IsResultRoute = isResultRoute;
            Factory = factory;
        }

        public Type RouteType { get; }

        public RouteEntryOperations Operations { get; }

        public LowerPresentationPolicy LowerPolicy { get; }

        public ScreenInstancePolicy InstancePolicy { get; }

        public bool IsResultRoute { get; }

        public Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> Factory { get; }
    }

    internal interface IScreenHandler
    {
        UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken);

        UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken);

        UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken);

        UniTask DeactivateAsync(CancellationToken cancellationToken);

        UniTask TerminateAsync(CancellationToken cancellationToken);

        object? CaptureState();

        UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }

    internal sealed class ScreenHandlerAdapter<TRoute> : IScreenHandler
        where TRoute : Route
    {
        private readonly IScreenLifecycleHandler<TRoute> _handler;

        public ScreenHandlerAdapter(IScreenLifecycleHandler<TRoute> handler) => _handler = handler;

        public UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken) => _handler.InitializeAsync(context, cancellationToken);

        public UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken) => _handler.PrepareAsync((TRoute)route, context, cancellationToken);

        public UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken) => _handler.ActivateAsync((TRoute)route, context, cancellationToken);

        public UniTask DeactivateAsync(CancellationToken cancellationToken) => _handler.DeactivateAsync(cancellationToken);

        public UniTask TerminateAsync(CancellationToken cancellationToken) => _handler.TerminateAsync(cancellationToken);

        public object? CaptureState() => (_handler as IScreenStateCapture)?.CaptureState();

        public UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => _handler is IScreenBackInputHandler backInputHandler ? backInputHandler.HandleBackInputAsync(cancellationToken) : UniTask.FromResult(ScreenBackInputResult.GoBack);
    }

    internal sealed class ScreenHandlerAdapter<TRoute, TResult> : IScreenHandler
        where TRoute : Route<TResult>
    {
        private readonly IScreenLifecycleHandler<TRoute, TResult> _handler;

        public ScreenHandlerAdapter(IScreenLifecycleHandler<TRoute, TResult> handler) => _handler = handler;

        public UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken) => _handler.InitializeAsync(context, cancellationToken);

        public UniTask PrepareAsync(Route route, ScreenPreparationContext context, CancellationToken cancellationToken) => _handler.PrepareAsync((TRoute)route, context, cancellationToken);

        public UniTask ActivateAsync(Route route, ScreenActivityContext context, CancellationToken cancellationToken) => _handler.ActivateAsync((TRoute)route, (ScreenActivityContext<TResult>)context, cancellationToken);

        public UniTask DeactivateAsync(CancellationToken cancellationToken) => _handler.DeactivateAsync(cancellationToken);

        public UniTask TerminateAsync(CancellationToken cancellationToken) => _handler.TerminateAsync(cancellationToken);

        public object? CaptureState() => (_handler as IScreenStateCapture)?.CaptureState();

        public UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => _handler is IScreenBackInputHandler backInputHandler ? backInputHandler.HandleBackInputAsync(cancellationToken) : UniTask.FromResult(ScreenBackInputResult.GoBack);
    }
}
