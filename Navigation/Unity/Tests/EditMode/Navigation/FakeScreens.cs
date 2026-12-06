using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation.Tests.EditMode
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

        public bool InputBlocked { get; private set; }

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

        public void SetInputBlocked(bool isBlocked)
        {
            if (InputBlocked == isBlocked)
                return;

            InputBlocked = isBlocked;
            _log.Add($"{_name}.InputBlocked({isBlocked})");
        }
    }

    internal class FakeScreen<TRoute> : Screen<TRoute>
        where TRoute : ScreenRoute
    {
        private readonly EventLog _log;
        private readonly LowerScreenPolicy _lowerPolicy;

        public FakeScreen(string name, EventLog log, LowerScreenPolicy lowerPolicy = LowerScreenPolicy.KeepVisible)
        {
            Name = name;
            _log = log;
            _lowerPolicy = lowerPolicy;
        }

        public string Name { get; }

        public override LowerScreenPolicy LowerScreenPolicy => _lowerPolicy;

        public object? StateToCapture { get; set; }

        public List<(TRoute Route, bool IsHistoryReturn, object? RestoredState)> Entries { get; } = new();

        public int ActivateCount { get; private set; }

        public int DeactivateCount { get; private set; }

        public int ExitCount { get; private set; }

        public Func<IScreenNavigator, UniTask>? OnActivate { get; set; }

        public TRoute BoundRoute => Route;

        public IScreenNavigator BoundNavigator => Navigator;

        public override UniTask OnEnterAsync(TRoute route, ScreenEnterContext context, CancellationToken cancellationToken)
        {
            context.TryGetRestoredState<object>(out var restoredState);
            Entries.Add((route, context.IsHistoryReturn, restoredState));
            _log.Add($"{Name}.Enter");
            return UniTask.CompletedTask;
        }

        public override async UniTask OnActivateAsync(CancellationToken cancellationToken)
        {
            ActivateCount++;
            _log.Add($"{Name}.Activate");
            if (OnActivate is not null)
                await OnActivate(Navigator);
        }

        public override UniTask OnDeactivateAsync(CancellationToken cancellationToken)
        {
            DeactivateCount++;
            _log.Add($"{Name}.Deactivate");
            return UniTask.CompletedTask;
        }

        public override UniTask OnExitAsync(CancellationToken cancellationToken)
        {
            ExitCount++;
            _log.Add($"{Name}.Exit");
            return UniTask.CompletedTask;
        }

        protected internal override object? CaptureState()
        {
            _log.Add($"{Name}.Capture");
            return StateToCapture;
        }
    }

    internal sealed class FakeBackInputScreen<TRoute> : FakeScreen<TRoute>
        where TRoute : ScreenRoute
    {
        public FakeBackInputScreen(string name, EventLog log, LowerScreenPolicy lowerPolicy = LowerScreenPolicy.KeepVisible)
            : base(name, log, lowerPolicy) { }

        public BackHandling BackInputToReturn { get; set; } = BackHandling.Propagate;

        public int BackInputCallCount { get; private set; }

        public override UniTask<BackHandling> OnBackAsync(CancellationToken cancellationToken)
        {
            BackInputCallCount++;
            return UniTask.FromResult(BackInputToReturn);
        }
    }

    internal sealed class FakeResultScreen<TRoute, TResult> : Screen<TRoute, TResult>
        where TRoute : ScreenRoute<TResult>
    {
        private readonly EventLog _log;
        private readonly LowerScreenPolicy _lowerPolicy;

        public FakeResultScreen(string name, EventLog log, LowerScreenPolicy lowerPolicy = LowerScreenPolicy.KeepVisible)
        {
            Name = name;
            _log = log;
            _lowerPolicy = lowerPolicy;
        }

        public string Name { get; }

        public override LowerScreenPolicy LowerScreenPolicy => _lowerPolicy;

        public List<TRoute> Entries { get; } = new();

        public int ActivateCount { get; private set; }

        public int DeactivateCount { get; private set; }

        public int ExitCount { get; private set; }

        public Action<FakeResultScreen<TRoute, TResult>>? OnActivate { get; set; }

        public bool IsCallCompleted => IsCompleted;

        public void SubmitResult(TResult result) => Complete(result);

        public void DismissCall() => Dismiss();

        public override UniTask OnEnterAsync(TRoute route, ScreenEnterContext context, CancellationToken cancellationToken)
        {
            Entries.Add(route);
            _log.Add($"{Name}.Enter");
            return UniTask.CompletedTask;
        }

        public override UniTask OnActivateAsync(CancellationToken cancellationToken)
        {
            ActivateCount++;
            _log.Add($"{Name}.Activate");
            OnActivate?.Invoke(this);
            return UniTask.CompletedTask;
        }

        public override UniTask OnDeactivateAsync(CancellationToken cancellationToken)
        {
            DeactivateCount++;
            _log.Add($"{Name}.Deactivate");
            return UniTask.CompletedTask;
        }

        public override UniTask OnExitAsync(CancellationToken cancellationToken)
        {
            ExitCount++;
            _log.Add($"{Name}.Exit");
            return UniTask.CompletedTask;
        }
    }

    internal sealed class ScreenPool<TRoute>
        where TRoute : ScreenRoute
    {
        private readonly string _name;
        private readonly EventLog _log;
        private readonly LowerScreenPolicy _lowerPolicy;
        private readonly Func<FakePresentation?> _presentationFactory;

        public ScreenPool(string name, EventLog log, LowerScreenPolicy lowerPolicy = LowerScreenPolicy.KeepVisible, Func<FakePresentation?>? presentationFactory = null)
        {
            _name = name;
            _log = log;
            _lowerPolicy = lowerPolicy;
            _presentationFactory = presentationFactory ?? (() => null);
        }

        public List<FakeScreen<TRoute>> Created { get; } = new();

        public List<FakePresentation?> Presentations { get; } = new();

        public ScreenRegistration CreateRegistration(Action<Screen<TRoute>>? teardown = null) =>
            ScreenRegistration.FromFactory<TRoute>(
                _ =>
                {
                    var screen = new FakeScreen<TRoute>(_name, _log, _lowerPolicy);
                    Created.Add(screen);
                    return UniTask.FromResult<Screen<TRoute>>(screen);
                },
                _ =>
                {
                    var presentation = _presentationFactory();
                    Presentations.Add(presentation);
                    return presentation;
                },
                teardown
            );
    }
}
