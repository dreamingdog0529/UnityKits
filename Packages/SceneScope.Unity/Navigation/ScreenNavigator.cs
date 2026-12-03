using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.SceneScope.Navigation
{
    public sealed class ScreenNavigator : IScreenNavigator
    {
        private static readonly Action<ILogger, string, string, Exception?> LogTransitionCompleted = LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(1, nameof(ScreenNavigator)), "画面遷移 {Operation} が終わった。対象は {ScreenRoute}");

        private static readonly Action<ILogger, string, Exception?> LogCallClosed = LoggerMessage.Define<string>(LogLevel.Debug, new EventId(2, nameof(ScreenNavigator)), "結果を返す画面 {ScreenRoute} が閉じた");

        private readonly IReadOnlyDictionary<Type, ScreenDefinition> _definitions;
        private readonly ILogger<ScreenNavigator> _logger;
        private readonly List<ScreenEntry> _entries = new();
        private readonly Dictionary<ScreenDefinition, ScreenInstance> _singleInstances = new();
        private readonly Queue<Func<UniTask>> _queuedOperations = new();
        private readonly AsyncReactiveProperty<bool> _isTransitioning = new(false);
        private bool _inLifecycleCallback;
        private bool _drainingQueued;
        private bool _shutdown;

        public ScreenNavigator(IEnumerable<ScreenDefinition> definitions, ILogger<ScreenNavigator> logger)
        {
            if (definitions == null)
                throw new ArgumentNullException(nameof(definitions));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            var map = new Dictionary<Type, ScreenDefinition>();
            foreach (var definition in definitions)
            {
                if (definition == null)
                    throw new ArgumentException("画面定義に null が含まれている", nameof(definitions));

                var routeType = definition.ScreenRouteType;
                if (map.ContainsKey(routeType))
                {
                    throw new InvalidOperationException($"画面ルート {routeType.Name} は既に登録されている");
                }

                map.Add(routeType, definition);
            }

            _definitions = map;
        }

        public int Depth => _entries.Count;

        public bool CanGoBack => _entries.Count > 1;

        public ScreenRoute? Current => _entries.Count > 0 ? _entries[_entries.Count - 1].ScreenRoute : null;

        public IReadOnlyList<ScreenRoute> History
        {
            get
            {
                var routes = new List<ScreenRoute>(_entries.Count);
                foreach (var entry in _entries)
                    routes.Add(entry.ScreenRoute);
                return routes;
            }
        }

        public IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState => _isTransitioning;

        private ScreenEntry? TopEntry => _entries.Count > 0 ? _entries[_entries.Count - 1] : null;

        public async UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default) => await ExecuteAsync(() => PushCoreAsync(route, RouteEntryOperations.Push, null, cancellationToken));

        public UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default) => ExecuteAsync(() => ReplaceCoreAsync(route, cancellationToken));

        public UniTask ResetToAsync(ScreenRoute route, CancellationToken cancellationToken = default) => ExecuteAsync(() => ResetCoreAsync(route, cancellationToken));

        public UniTask PopAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(async () =>
            {
                if (!await PopCoreAsync(cancellationToken))
                {
                    throw new InvalidOperationException("戻り先の画面がない");
                }
            });

        public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => PopCoreAsync(cancellationToken));

        public UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => HandleBackInputCoreAsync(cancellationToken));

        private async UniTask<bool> HandleBackInputCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top == null)
                return false;

            if (top.Instance?.Handler is { } handler)
            {
                var result = await InvokeEffectAsync(() => handler.HandleBackInputAsync(cancellationToken));
                if (result == BackInputResult.Consumed)
                    return true;
            }

            if (await PopCoreAsync(cancellationToken))
                return true;

            if (top.Call != null)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                DeliverCallAfterRemoval(removed.Call!);
                LogTransitionCompleted(_logger, "Pop", removed.ScreenRoute.GetType().Name, null);
                return true;
            }

            return false;
        }

        public UniTask ReloadAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => ReloadCoreAsync(cancellationToken));

        public async UniTask<ScreenCallResult<TResult>> InvokeAndResumeAfterReactivationAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var slot = new CallSlot(this, expectsResult: true);
            slot.OutcomeFactory = (hasResult, result) => new ScreenCallResult<TResult>(hasResult, hasResult ? (TResult)result! : default!);
            slot.ActivityContextFactory = (navigation, isFirst) => new ScreenActivityContext<TResult>(navigation, isFirst, new ScreenCall<TResult>(slot));
            var entry = await ExecuteAsync(() => PushCoreAsync(route, RouteEntryOperations.Invoke, slot, cancellationToken));
            slot.Entry = entry;

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(() => OnCallCancellationRequested(entry, slot));
                return (ScreenCallResult<TResult>)(await slot.Completion.Task)!;
            }

            return (ScreenCallResult<TResult>)(await slot.Completion.Task)!;
        }

        public async UniTask InvokeAndResumeAfterReactivationAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var slot = new CallSlot(this, expectsResult: false);
            var entry = await ExecuteAsync(() => PushCoreAsync(route, RouteEntryOperations.Invoke, slot, cancellationToken));
            slot.Entry = entry;

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(() => OnCallCancellationRequested(entry, slot));
                await slot.Completion.Task;
                return;
            }

            await slot.Completion.Task;
        }

        public UniTask ShutdownAsync(CancellationToken cancellationToken = default)
        {
            if (_shutdown)
                return UniTask.CompletedTask;

            return ExecuteAsync(async () =>
            {
                _shutdown = true;
                while (_entries.Count > 0)
                {
                    var removed = await RemoveTopCoreAsync(cancellationToken);
                    removed.Call?.DeliverOutcome();
                }
            });
        }

        public void EnqueuePush(ScreenRoute route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueueOperation(() => PushCoreAsync(route, RouteEntryOperations.Push, null, default));
        }

        public void EnqueueReplace(ScreenRoute route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueueOperation(() => ReplaceCoreAsync(route, default));
        }

        public void EnqueueResetTo(ScreenRoute route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueueOperation(() => ResetCoreAsync(route, default));
        }

        public void EnqueuePop() => EnqueueOperation(async () => await PopCoreAsync(default));

        public UniTask ClearHistoryAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => ClearHistoryCoreAsync(cancellationToken));

        private async UniTask ClearHistoryCoreAsync(CancellationToken cancellationToken)
        {
            while (_entries.Count > 1)
            {
                var entry = _entries[0];
                if (entry.IsShown)
                    await HideEntryAsync(entry, cancellationToken);
                _entries.RemoveAt(0);
                await ReleaseInstanceIfOrphanedAsync(entry, cancellationToken);
                if (entry.Call != null)
                    DeliverCallAfterRemoval(entry.Call);
            }
        }

        private async UniTask ExecuteAsync(Func<UniTask> operation)
        {
            EnsureCanStartOperation();
            await RunTransitionAsync(operation);
            await DrainQueuedAsync();
        }

        private async UniTask<T> ExecuteAsync<T>(Func<UniTask<T>> operation)
        {
            EnsureCanStartOperation();
            var result = await RunTransitionAsync(operation);
            await DrainQueuedAsync();
            return result;
        }

        private async UniTask RunTransitionAsync(Func<UniTask> operation)
        {
            _isTransitioning.Value = true;
            try
            {
                await operation();
            }
            finally
            {
                _isTransitioning.Value = false;
            }
        }

        private async UniTask<T> RunTransitionAsync<T>(Func<UniTask<T>> operation)
        {
            _isTransitioning.Value = true;
            try
            {
                return await operation();
            }
            finally
            {
                _isTransitioning.Value = false;
            }
        }

        private void EnqueueOperation(Func<UniTask> operation)
        {
            if (_shutdown)
                throw new ObjectDisposedException(nameof(ScreenNavigator));

            _queuedOperations.Enqueue(operation);
            if (!_isTransitioning.Value && !_inLifecycleCallback && !_drainingQueued)
            {
                DrainQueuedAsync().Forget();
            }
        }

        private async UniTask DrainQueuedAsync()
        {
            if (_drainingQueued)
                return;

            _drainingQueued = true;
            try
            {
                while (_queuedOperations.Count > 0)
                {
                    var queued = _queuedOperations.Dequeue();
                    try
                    {
                        await RunTransitionAsync(queued);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "予約された画面遷移が失敗した");
                    }
                }
            }
            finally
            {
                _drainingQueued = false;
            }
        }

        private void EnsureCanStartOperation()
        {
            if (_shutdown)
                throw new ObjectDisposedException(nameof(ScreenNavigator));
            if (_isTransitioning.Value || _inLifecycleCallback)
            {
                throw new InvalidOperationException("遷移の実行中に別の遷移は始められない。ライフサイクルコールバックの中からは Enqueue 系を使う");
            }
        }

        private async UniTask InvokeEffectAsync(Func<UniTask> effect)
        {
            _inLifecycleCallback = true;
            try
            {
                await effect();
            }
            finally
            {
                _inLifecycleCallback = false;
            }
        }

        private async UniTask<T> InvokeEffectAsync<T>(Func<UniTask<T>> effect)
        {
            _inLifecycleCallback = true;
            try
            {
                return await effect();
            }
            finally
            {
                _inLifecycleCallback = false;
            }
        }

        private ScreenDefinition GetDefinition(ScreenRoute route, RouteEntryOperations operation)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var routeType = route.GetType();
            if (!_definitions.TryGetValue(routeType, out var definition))
            {
                throw new InvalidOperationException($"画面ルート {routeType.Name} は登録されていない");
            }

            if (definition.IsResultScreenRoute && operation != RouteEntryOperations.Invoke)
            {
                throw new InvalidOperationException($"画面ルート {routeType.Name} は結果を返すため、InvokeAndResumeAfterReactivationAsync で開く");
            }

            if (!definition.AllowedOperations.HasFlag(operation))
            {
                throw new InvalidOperationException($"画面ルート {routeType.Name} への {operation} は許可されていない");
            }

            return definition;
        }

        private async UniTask<ScreenEntry> PushCoreAsync(ScreenRoute route, RouteEntryOperations operation, CallSlot? call, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, operation);

            var top = TopEntry;
            if (top != null)
                await ApplyCoverAsync(top, definition.LowerScreenPolicy, cancellationToken);

            var entry = await AddTopAsync(definition, route, call, cancellationToken);
            LogTransitionCompleted(_logger, operation.ToString(), route.GetType().Name, null);
            return entry;
        }

        private async UniTask<ScreenEntry> AddTopAsync(ScreenDefinition definition, ScreenRoute route, CallSlot? call, CancellationToken cancellationToken)
        {
            var entry = new ScreenEntry
            {
                Definition = definition,
                ScreenRoute = route,
                Call = call,
            };
            if (call != null)
                call.Entry = entry;
            _entries.Add(entry);

            await EnsureInstanceAsync(entry, ScreenPreparationReason.NewEntry, cancellationToken);
            await ShowEntryAsync(entry, cancellationToken);
            await ActivateEntryAsync(entry, cancellationToken);
            return entry;
        }

        private async UniTask ReplaceCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, RouteEntryOperations.Replace);

            if (_entries.Count > 0)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                if (removed.Call != null)
                    DeliverCallAfterRemoval(removed.Call);
            }

            var top = TopEntry;
            if (top != null)
                await ApplyCoverAsync(top, definition.LowerScreenPolicy, cancellationToken);

            await AddTopAsync(definition, route, null, cancellationToken);
            LogTransitionCompleted(_logger, nameof(RouteEntryOperations.Replace), route.GetType().Name, null);
        }

        private async UniTask ResetCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, RouteEntryOperations.Reset);

            while (_entries.Count > 0)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                if (removed.Call != null)
                    DeliverCallAfterRemoval(removed.Call);
            }

            await AddTopAsync(definition, route, null, cancellationToken);
            LogTransitionCompleted(_logger, nameof(RouteEntryOperations.Reset), route.GetType().Name, null);
        }

        private async UniTask<bool> PopCoreAsync(CancellationToken cancellationToken)
        {
            if (_entries.Count <= 1)
                return false;

            var removed = await RemoveTopCoreAsync(cancellationToken);
            await RevealTopAsync(cancellationToken);
            if (removed.Call != null)
                DeliverCallAfterRemoval(removed.Call);
            LogTransitionCompleted(_logger, "Pop", removed.ScreenRoute.GetType().Name, null);
            return true;
        }

        private async UniTask ReloadCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry ?? throw new InvalidOperationException("履歴が空だ");

            if (top.IsForeground)
                await DeactivateEntryAsync(top, captureState: false, cancellationToken);

            if (top.IsShown)
                await HideEntryAsync(top, cancellationToken);

            top.SavedState = null;
            await ReleaseInstanceAsync(top, cancellationToken);
            top.ActivationCount = 0;

            await EnsureInstanceAsync(top, ScreenPreparationReason.Reload, cancellationToken);
            await ShowEntryAsync(top, cancellationToken);
            await ActivateEntryAsync(top, cancellationToken);
            LogTransitionCompleted(_logger, "Reload", top.ScreenRoute.GetType().Name, null);
        }

        private async UniTask<ScreenEntry> RemoveTopCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry ?? throw new InvalidOperationException("履歴が空だ");

            if (top.IsForeground)
                await DeactivateEntryAsync(top, cancellationToken);
            if (top.IsShown)
                await HideEntryAsync(top, cancellationToken);

            _entries.RemoveAt(_entries.Count - 1);
            await ReleaseInstanceIfOrphanedAsync(top, cancellationToken);
            return top;
        }

        private async UniTask RevealTopAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top == null)
                return;

            top.AppliedLowerScreenPolicy = null;
            await EnsureInstanceAsync(top, ScreenPreparationReason.HistoryReturn, cancellationToken);

            var presentation = top.Instance?.Presentation;
            if (presentation != null)
            {
                presentation.SetInputBoundary(false);
                if (!top.IsShown)
                    await ShowEntryAsync(top, cancellationToken);
            }

            await ActivateEntryAsync(top, cancellationToken);
        }

        private async UniTask ApplyCoverAsync(ScreenEntry entry, LowerPresentationPolicy policy, CancellationToken cancellationToken)
        {
            if (entry.IsForeground)
                await DeactivateEntryAsync(entry, cancellationToken);

            var presentation = entry.Instance?.Presentation;
            if (presentation != null)
            {
                switch (policy)
                {
                    case LowerPresentationPolicy.Preserve:
                        if (!entry.IsShown)
                            await ShowEntryAsync(entry, cancellationToken);
                        presentation.SetInputBoundary(true);
                        break;
                    case LowerPresentationPolicy.HideAndRetain:
                    case LowerPresentationPolicy.HideAndRelease:
                        if (entry.IsShown)
                            await HideEntryAsync(entry, cancellationToken);
                        presentation.SetInputBoundary(false);
                        break;
                }
            }

            if (policy == LowerPresentationPolicy.HideAndRelease)
            {
                await ReleaseInstanceAsync(entry, cancellationToken);
            }

            entry.AppliedLowerScreenPolicy = policy;
        }

        private async UniTask EnsureInstanceAsync(ScreenEntry entry, ScreenPreparationReason reason, CancellationToken cancellationToken)
        {
            var definition = entry.Definition;
            if (entry.Instance == null)
            {
                if (definition.InstancePolicy == ScreenInstancePolicy.Single && _singleInstances.TryGetValue(definition, out var shared))
                {
                    entry.Instance = shared;
                }
                else
                {
                    entry.Instance = await CreateInstanceAsync(definition, cancellationToken);
                }
            }

            var instance = entry.Instance!;
            if (!ReferenceEquals(instance.BoundEntry, entry))
            {
                var context = new ScreenPreparationContext(entry.SavedState, reason);
                entry.SavedState = null;
                await InvokeEffectAsync(() => instance.Handler.PrepareAsync(entry.ScreenRoute, context, cancellationToken));
                instance.BoundEntry = entry;
            }
        }

        private async UniTask<ScreenInstance> CreateInstanceAsync(ScreenDefinition definition, CancellationToken cancellationToken)
        {
            var created = await InvokeEffectAsync(() => definition.CreateAsync(cancellationToken));
            if (created == null)
            {
                throw new InvalidOperationException($"画面ルート {definition.ScreenRouteType.Name} の定義が画面を返さなかった");
            }

            var instance = new ScreenInstance
            {
                Definition = definition,
                Handler = created.Handler,
                Presentation = created.Presentation,
                Created = created,
            };

            await InvokeEffectAsync(() => instance.Handler.InitializeAsync(cancellationToken));

            if (definition.InstancePolicy == ScreenInstancePolicy.Single)
            {
                _singleInstances.Add(definition, instance);
            }

            return instance;
        }

        private async UniTask ReleaseInstanceIfOrphanedAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance;
            if (instance == null)
                return;

            foreach (var other in _entries)
            {
                if (ReferenceEquals(other.Instance, instance))
                    return;
            }

            await ReleaseInstanceAsync(entry, cancellationToken);
        }

        private async UniTask ReleaseInstanceAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance;
            if (instance == null)
                return;

            foreach (var other in _entries)
            {
                if (ReferenceEquals(other.Instance, instance))
                    other.Instance = null;
            }

            entry.Instance = null;
            instance.BoundEntry = null;

            if (instance.Definition.InstancePolicy == ScreenInstancePolicy.Single && _singleInstances.TryGetValue(instance.Definition, out var registered) && ReferenceEquals(registered, instance))
            {
                _singleInstances.Remove(instance.Definition);
            }

            await InvokeEffectAsync(() => instance.Handler.TerminateAsync(cancellationToken));
            instance.Created.Teardown();
        }

        private async UniTask ActivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            var isFirstActivation = entry.ActivationCount == 0;
            entry.ActivationCount++;

            var context = entry.Call?.ActivityContextFactory != null ? entry.Call.ActivityContextFactory(this, isFirstActivation) : new ScreenActivityContext(this, isFirstActivation);

            await InvokeEffectAsync(() => instance.Handler.ActivateAsync(entry.ScreenRoute, context, cancellationToken));
            entry.IsForeground = true;
        }

        private async UniTask DeactivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken) => await DeactivateEntryAsync(entry, captureState: true, cancellationToken);

        // 状態の保存は履歴側の概念なので、Reloadでは状態を保存しない
        private async UniTask DeactivateEntryAsync(ScreenEntry entry, bool captureState, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            await InvokeEffectAsync(() => instance.Handler.DeactivateAsync(cancellationToken));
            entry.IsForeground = false;

            if (!captureState)
                return;

            var captured = instance.Handler.CaptureState();
            if (captured != null)
                entry.SavedState = captured;
        }

        private async UniTask ShowEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var presentation = entry.Instance?.Presentation;
            if (presentation == null)
                return;

            await InvokeEffectAsync(() => presentation.ShowAsync(cancellationToken));
            entry.IsShown = true;
        }

        private async UniTask HideEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var presentation = entry.Instance?.Presentation;
            if (presentation == null)
                return;

            await InvokeEffectAsync(() => presentation.HideAsync(cancellationToken));
            entry.IsShown = false;
        }

        private void DeliverCallAfterRemoval(CallSlot slot)
        {
            if (slot.CallerCancellationRequested)
                slot.CancelWait();
            else
                slot.DeliverOutcome();
        }

        private void OnCallCancellationRequested(ScreenEntry entry, CallSlot slot)
        {
            if (slot.IsCompleted)
                return;
            slot.MarkCallerCancellationRequested();

            if (!_entries.Contains(entry) || !ReferenceEquals(TopEntry, entry))
            {
                slot.CancelWait();
                return;
            }

            RequestCallClose(entry, slot);
        }

        private void RequestCallClose(ScreenEntry entry, CallSlot slot)
        {
            if (!ReferenceEquals(TopEntry, entry))
            {
                throw new InvalidOperationException("一番上の画面でない間は結果を提出できない");
            }

            if (_isTransitioning.Value || _inLifecycleCallback)
            {
                _queuedOperations.Enqueue(() => CloseCallCoreAsync(entry, slot, default));
                return;
            }

            CloseCallAndObserveAsync(entry, slot).Forget();
        }

        private async UniTaskVoid CloseCallAndObserveAsync(ScreenEntry entry, CallSlot slot)
        {
            try
            {
                await ExecuteAsync(() => CloseCallCoreAsync(entry, slot, default));
            }
            catch (Exception exception)
            {
                slot.TrySetException(exception);
            }
        }

        private async UniTask CloseCallCoreAsync(ScreenEntry entry, CallSlot slot, CancellationToken cancellationToken)
        {
            if (_entries.Contains(entry) && ReferenceEquals(TopEntry, entry))
            {
                await RemoveTopCoreAsync(cancellationToken);
                await RevealTopAsync(cancellationToken);
            }

            if (slot.CallerCancellationRequested)
                slot.CancelWait();
            else
                slot.DeliverOutcome();

            LogCallClosed(_logger, entry.ScreenRoute.GetType().Name, null);
        }

        private sealed class ScreenEntry
        {
            public ScreenDefinition Definition { get; set; } = null!;
            public ScreenRoute ScreenRoute { get; set; } = null!;
            public CallSlot? Call { get; set; }
            public ScreenInstance? Instance { get; set; }
            public object? SavedState { get; set; }
            public bool IsForeground { get; set; }
            public bool IsShown { get; set; }
            public int ActivationCount { get; set; }
            public LowerPresentationPolicy? AppliedLowerScreenPolicy { get; set; }
        }

        private sealed class ScreenInstance
        {
            public ScreenDefinition Definition { get; set; } = null!;
            public IScreenHandler Handler { get; set; } = null!;
            public IScreenPresentation? Presentation { get; set; }
            public CreatedScreen Created { get; set; } = null!;
            public ScreenEntry? BoundEntry { get; set; }
        }

        private sealed class CallSlot : ICallControl
        {
            private readonly ScreenNavigator _navigator;

            public CallSlot(ScreenNavigator navigator, bool expectsResult)
            {
                _navigator = navigator;
                ExpectsResult = expectsResult;
            }

            public UniTaskCompletionSource<object?> Completion { get; } = new();

            public bool ExpectsResult { get; }

            public Func<bool, object?, object?>? OutcomeFactory { get; set; }

            public bool CallerCancellationRequested { get; private set; }

            public ScreenEntry Entry { get; set; } = null!;

            public Func<IScreenNavigator, bool, ScreenActivityContext>? ActivityContextFactory { get; set; }

            public bool IsCompleted { get; private set; }

            public bool HasResult { get; private set; }

            public object? Result { get; private set; }

            bool ICallControl.IsCompleted => IsCompleted;

            void ICallControl.Complete(object? result)
            {
                if (IsCompleted)
                    throw new InvalidOperationException("この呼び出しは既に完了している");

                IsCompleted = true;
                HasResult = true;
                Result = result;
                _navigator.RequestCallClose(Entry, this);
            }

            void ICallControl.DismissWithoutResult()
            {
                if (IsCompleted)
                    throw new InvalidOperationException("この呼び出しは既に完了している");

                MarkDismissed();
                _navigator.RequestCallClose(Entry, this);
            }

            public void MarkCallerCancellationRequested()
            {
                CallerCancellationRequested = true;
                MarkDismissed();
            }

            public void MarkDismissed()
            {
                IsCompleted = true;
                HasResult = false;
                Result = null;
            }

            public void DeliverOutcome() => Completion.TrySetResult(OutcomeFactory != null ? OutcomeFactory(HasResult, Result) : Result);

            public void CancelWait() => Completion.TrySetCanceled();

            public void TrySetException(Exception exception) => Completion.TrySetException(exception);
        }
    }
}
