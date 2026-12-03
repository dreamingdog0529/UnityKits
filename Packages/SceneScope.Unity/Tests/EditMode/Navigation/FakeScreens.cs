using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation.Tests.EditMode
{
    internal sealed class EventLog
    {
        public List<string> Events { get; } = new();

        public void Add(string entry) => Events.Add(entry);

        public void Clear() => Events.Clear();
    }

    internal sealed class RouteA : ScreenRoute { }

    internal sealed class RouteB : ScreenRoute { }

    internal sealed class RouteC : ScreenRoute { }

    internal sealed class RouteD : ScreenRoute { }

    internal sealed class ChapterRoute : ScreenRoute
    {
        public ChapterRoute(int chapter) => Chapter = chapter;

        public int Chapter { get; }
    }

    internal sealed class ConfirmRoute : ScreenRoute<bool> { }

    internal sealed class FakePresentation : IScreenPresentation
    {
        private readonly string _name;
        private readonly EventLog _log;

        public FakePresentation(string name, EventLog log)
        {
            _name = name;
            _log = log;
        }

        public bool Shown { get; private set; }

        public bool Boundary { get; private set; }

        public UniTask ShowAsync(CancellationToken cancellationToken)
        {
            Shown = true;
            _log.Add($"{_name}.Show");
            return UniTask.CompletedTask;
        }

        public UniTask HideAsync(CancellationToken cancellationToken)
        {
            Shown = false;
            _log.Add($"{_name}.Hide");
            return UniTask.CompletedTask;
        }

        public void SetInputBoundary(bool isBlocked)
        {
            if (Boundary == isBlocked)
                return;
            Boundary = isBlocked;
            _log.Add($"{_name}.Boundary({isBlocked})");
        }
    }

    internal class FakeScreenHandler<TRoute> : IScreenLifecycleHandler<TRoute>, IScreenStateCapture
        where TRoute : ScreenRoute
    {
        private readonly EventLog _log;

        public FakeScreenHandler(string name, EventLog log)
        {
            Name = name;
            _log = log;
        }

        public string Name { get; }

        public object? StateToCapture { get; set; }

        public List<(TRoute ScreenRoute, object? SavedState, ScreenPreparationReason Reason)> Preparations { get; } = new();

        public List<TRoute> Activations { get; } = new();

        public int InitializeCount { get; private set; }

        public int TerminateCount { get; private set; }

        public int DeactivateCount { get; private set; }

        public Func<ScreenActivityContext, UniTask>? OnActivate { get; set; }

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            InitializeCount++;
            _log.Add($"{Name}.Initialize");
            return UniTask.CompletedTask;
        }

        public UniTask TerminateAsync(CancellationToken cancellationToken)
        {
            TerminateCount++;
            _log.Add($"{Name}.Terminate");
            return UniTask.CompletedTask;
        }

        public UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken)
        {
            Preparations.Add((route, context.SavedState, context.Reason));
            _log.Add($"{Name}.Prepare");
            return UniTask.CompletedTask;
        }

        public async UniTask ActivateAsync(TRoute route, ScreenActivityContext context, CancellationToken cancellationToken)
        {
            Activations.Add(route);
            _log.Add($"{Name}.Activate");
            if (OnActivate != null)
                await OnActivate(context);
        }

        public UniTask DeactivateAsync(CancellationToken cancellationToken)
        {
            DeactivateCount++;
            _log.Add($"{Name}.Deactivate");
            return UniTask.CompletedTask;
        }

        public object? CaptureState()
        {
            _log.Add($"{Name}.Capture");
            return StateToCapture;
        }
    }

    internal sealed class FakeBackInputScreenHandler<TRoute> : FakeScreenHandler<TRoute>, IScreenBackInputHandler
        where TRoute : ScreenRoute
    {
        public FakeBackInputScreenHandler(string name, EventLog log)
            : base(name, log) { }

        public BackInputResult BackInputToReturn { get; set; } = BackInputResult.GoBack;

        public int BackInputCallCount { get; private set; }

        public UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken)
        {
            BackInputCallCount++;
            return UniTask.FromResult(BackInputToReturn);
        }
    }

    internal sealed class FakeResultHandler<TRoute, TResult> : IScreenLifecycleHandler<TRoute, TResult>, IScreenStateCapture
        where TRoute : ScreenRoute<TResult>
    {
        private readonly EventLog _log;

        public FakeResultHandler(string name, EventLog log)
        {
            Name = name;
            _log = log;
        }

        public string Name { get; }

        public List<TRoute> Activations { get; } = new();

        public int TerminateCount { get; private set; }

        public int DeactivateCount { get; private set; }

        public ScreenCall<TResult>? LastCall { get; private set; }

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            _log.Add($"{Name}.Initialize");
            return UniTask.CompletedTask;
        }

        public UniTask TerminateAsync(CancellationToken cancellationToken)
        {
            TerminateCount++;
            _log.Add($"{Name}.Terminate");
            return UniTask.CompletedTask;
        }

        public UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken)
        {
            _log.Add($"{Name}.Prepare");
            return UniTask.CompletedTask;
        }

        public UniTask ActivateAsync(TRoute route, ScreenActivityContext<TResult> context, CancellationToken cancellationToken)
        {
            Activations.Add(route);
            LastCall = context.Call;
            _log.Add($"{Name}.Activate");
            return UniTask.CompletedTask;
        }

        public UniTask DeactivateAsync(CancellationToken cancellationToken)
        {
            DeactivateCount++;
            _log.Add($"{Name}.Deactivate");
            return UniTask.CompletedTask;
        }

        public object? CaptureState()
        {
            _log.Add($"{Name}.Capture");
            return null;
        }
    }

    internal sealed class HandlerPool<TRoute>
        where TRoute : ScreenRoute
    {
        private readonly string _name;
        private readonly EventLog _log;
        private readonly Func<FakePresentation?> _presentationFactory;

        public HandlerPool(string name, EventLog log, Func<FakePresentation?>? presentationFactory = null)
        {
            _name = name;
            _log = log;
            _presentationFactory = presentationFactory ?? (() => null);
        }

        public List<FakeScreenHandler<TRoute>> Created { get; } = new();

        public List<FakePresentation?> Presentations { get; } = new();

        public UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken)
        {
            var handler = new FakeScreenHandler<TRoute>(_name, _log);
            Created.Add(handler);
            var presentation = _presentationFactory();
            Presentations.Add(presentation);
            return UniTask.FromResult(CreatedScreen.Create(handler, presentation));
        }
    }

    internal sealed class FakeScreenDefinition<TRoute> : ScreenDefinition
        where TRoute : ScreenRoute
    {
        private readonly Func<CancellationToken, UniTask<CreatedScreen>> _factory;

        public FakeScreenDefinition(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, Func<CancellationToken, UniTask<CreatedScreen>> factory)
            : this(operations, lowerPolicy, ScreenInstancePolicy.Single, factory) { }

        public FakeScreenDefinition(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, ScreenInstancePolicy instancePolicy, Func<CancellationToken, UniTask<CreatedScreen>> factory)
        {
            AllowedOperations = operations;
            LowerScreenPolicy = lowerPolicy;
            InstancePolicy = instancePolicy;
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public override Type ScreenRouteType => typeof(TRoute);

        public override RouteEntryOperations AllowedOperations { get; }

        public override LowerPresentationPolicy LowerScreenPolicy { get; }

        public override ScreenInstancePolicy InstancePolicy { get; }

        protected override UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken) => _factory(cancellationToken);
    }

    internal static class FakeScreenDefinition
    {
        public static ScreenDefinition Create<TRoute>(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, Func<CancellationToken, UniTask<CreatedScreen>> factory)
            where TRoute : ScreenRoute => new FakeScreenDefinition<TRoute>(operations, lowerPolicy, factory);

        public static ScreenDefinition Create<TRoute>(RouteEntryOperations operations, LowerPresentationPolicy lowerPolicy, ScreenInstancePolicy instancePolicy, Func<CancellationToken, UniTask<CreatedScreen>> factory)
            where TRoute : ScreenRoute => new FakeScreenDefinition<TRoute>(operations, lowerPolicy, instancePolicy, factory);
    }
}
