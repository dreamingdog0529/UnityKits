using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>ルートへ入る操作として許可するもの</summary>
    [Flags]
    public enum RouteEntryOperations
    {
        None = 0,
        Push = 1,
        Replace = 2,
        Reset = 4,
        Invoke = 8,

        /// <summary>履歴に入らないタブ型のシートとして使う</summary>
        Sheet = 16,
    }

    /// <summary>画面インスタンスの持ち方</summary>
    public enum ScreenInstancePolicy
    {
        /// <summary>
        /// 定義ごとに生きているインスタンスは1つだけ。同じ定義の訪問が複数あっても
        /// インスタンスは共有し、訪問ごとの状態は履歴側が覚える
        /// </summary>
        Single,

        /// <summary>訪問ごとに独立したインスタンスを作る</summary>
        Multiple,
    }

    /// <summary>上に画面が積まれたとき、下の画面をどう扱うか</summary>
    public enum LowerPresentationPolicy
    {
        /// <summary>表示もインスタンスも保ち、入力境界を立てる</summary>
        Preserve,

        /// <summary>表示もインスタンスも保ち、常に入力境界を立てる</summary>
        Modal,

        /// <summary>隠して、インスタンスは保つ</summary>
        HideAndRetain,

        /// <summary>隠してインスタンスは解放する。履歴は残り、戻るときに再構築される</summary>
        HideAndRelease,
    }

    /// <summary>ファクトリが作った画面。ライフサイクルの担い手と、任意の表示実装の組</summary>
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

    /// <summary>遷移先の定義一式。どのルートがどの画面で開けるかを Navigator に教える</summary>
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

    /// <summary><see cref="ScreenCatalog"/> を組み立てるための登録口</summary>
    public sealed class ScreenCatalogBuilder
    {
        private readonly Dictionary<Type, ScreenDefinition> _definitions = new();

        internal IReadOnlyDictionary<Type, ScreenDefinition> Definitions => _definitions;

        /// <summary>インスタンス方針は <see cref="ScreenInstancePolicy.Single"/> でルートを登録する</summary>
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

    /// <summary>ルート1つ分の定義。カタログの中身</summary>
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

    /// <summary>型付きライフサイクルを Navigator が扱う形へそろえた内部の受け口</summary>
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
