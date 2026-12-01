using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SceneScope.Navigation
{
    /// <summary><see cref="IScreenNavigator"/> の実装。画面の履歴とライフサイクルを1つのスタックで管理する</summary>
    public sealed class ScreenNavigator : IScreenNavigator
    {
        private static readonly Action<ILogger, string, string, Exception?> LogTransitionCompleted = LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(1, nameof(ScreenNavigator)), "画面遷移 {Operation} が終わった。対象は {Route}");

        private static readonly Action<ILogger, string, Exception?> LogCallClosed = LoggerMessage.Define<string>(LogLevel.Debug, new EventId(2, nameof(ScreenNavigator)), "結果を返す画面 {Route} が閉じた");

        private readonly ScreenCatalog _catalog;
        private readonly ILogger<ScreenNavigator> _logger;
        private readonly List<ScreenEntry> _entries = new();
        private readonly Dictionary<ScreenDefinition, ScreenInstance> _singleInstances = new();
        private readonly List<SheetSlot> _sheets = new();
        private SheetSlot? _activeSheet;
        private readonly Queue<Func<UniTask>> _postedOperations = new();
        private readonly AsyncReactiveProperty<bool> _isTransitioning = new(false);
        private readonly IScreenNavigation _navigation;
        private bool _inLifecycleCallback;
        private bool _drainingPosted;
        private bool _shutdown;

        public ScreenNavigator(ScreenCatalog catalog, ILogger<ScreenNavigator>? logger = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _logger = logger ?? NullLogger<ScreenNavigator>.Instance;
            _navigation = new BoundNavigation(this);
        }

        public int Depth => _entries.Count;

        public bool CanGoBack => _entries.Count > 1;

        public Route? Current => _entries.Count > 0 ? _entries[_entries.Count - 1].Route : null;

        public IReadOnlyList<Route> History
        {
            get
            {
                var routes = new List<Route>(_entries.Count);
                foreach (var entry in _entries)
                    routes.Add(entry.Route);
                return routes;
            }
        }

        public bool IsTransitioning => _isTransitioning.Value;

        public IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState => _isTransitioning;

        private ScreenEntry? TopEntry => _entries.Count > 0 ? _entries[_entries.Count - 1] : null;

        public async UniTask PushAsync(Route route, CancellationToken cancellationToken = default) => await ExecuteAsync(() => PushCoreAsync(route, RouteEntryOperations.Push, null, cancellationToken));

        public UniTask ReplaceAsync(Route route, CancellationToken cancellationToken = default) => ExecuteAsync(() => ReplaceCoreAsync(route, cancellationToken));

        public UniTask ResetAsync(Route route, CancellationToken cancellationToken = default) => ExecuteAsync(() => ResetCoreAsync(route, cancellationToken));

        public UniTask BackAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(async () =>
            {
                if (!await BackCoreAsync(cancellationToken))
                {
                    throw new InvalidOperationException("戻り先の画面がない");
                }
            });

        public UniTask<bool> TryBackAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => BackCoreAsync(cancellationToken));

        public UniTask<bool> TryHandleBackInputAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => TryHandleBackInputCoreAsync(cancellationToken));

        private async UniTask<bool> TryHandleBackInputCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top == null)
                return false;

            if (top.Instance?.Handler is { } handler)
            {
                var result = await InvokeEffectAsync(() => handler.HandleBackInputAsync(cancellationToken));
                if (result == ScreenBackInputResult.Consumed)
                    return true;
            }

            if (await BackCoreAsync(cancellationToken))
                return true;

            // 履歴が1つだけでも、一番上が呼び出しのエントリなら戻る入力で閉じる。
            // BackCoreAsync が false を返した時点でスタックは変わっていない
            if (top.Call != null)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                DeliverCallAfterRemoval(removed.Call!, viaBack: true);
                LogTransitionCompleted(_logger, "Back", removed.Route.GetType().Name, null);
                return true;
            }

            return false;
        }

        public UniTask ReloadAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => ReloadCoreAsync(cancellationToken));

        // ---- シート（履歴に入らないタブ型の画面） ----

        public Route? ActiveSheet => _activeSheet?.Route;

        public IReadOnlyList<Route> Sheets
        {
            get
            {
                var routes = new List<Route>(_sheets.Count);
                foreach (var slot in _sheets)
                {
                    routes.Add(slot.Route);
                }

                return routes;
            }
        }

        public UniTask RegisterSheetAsync(Route route, CancellationToken cancellationToken = default) => ExecuteAsync(() => RegisterSheetCoreAsync(route, cancellationToken));

        public UniTask ShowSheetAsync(Route route, CancellationToken cancellationToken = default) => ExecuteAsync(() => ShowSheetCoreAsync(route, cancellationToken));

        public UniTask HideSheetAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => HideSheetCoreAsync(cancellationToken));

        public UniTask UnregisterSheetAsync(Route route, CancellationToken cancellationToken = default) => ExecuteAsync(() => UnregisterSheetCoreAsync(route, cancellationToken));

        private SheetSlot? FindSheet(Type routeType)
        {
            foreach (var slot in _sheets)
            {
                if (slot.Definition.RouteType == routeType)
                    return slot;
            }

            return null;
        }

        private async UniTask RegisterSheetCoreAsync(Route route, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, RouteEntryOperations.Sheet);
            if (FindSheet(route.GetType()) != null)
                throw new InvalidOperationException($"ルート {route.GetType().Name} のシートは既に登録されている");

            var instance = await CreateInstanceAsync(definition, registerAsSingle: false, cancellationToken);
            var slot = new SheetSlot
            {
                Definition = definition,
                Route = route,
                Instance = instance,
            };
            await InvokeEffectAsync(() => instance.Handler.PrepareAsync(route, new ScreenPreparationContext(null, ScreenPreparationReason.NewEntry), cancellationToken));
            _sheets.Add(slot);
            LogTransitionCompleted(_logger, "RegisterSheet", route.GetType().Name, null);
        }

        private async UniTask ShowSheetCoreAsync(Route route, CancellationToken cancellationToken)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var slot = FindSheet(route.GetType()) ?? throw new InvalidOperationException($"ルート {route.GetType().Name} のシートは登録されていない");
            if (ReferenceEquals(_activeSheet, slot))
                return;

            if (_activeSheet != null)
            {
                if (_activeSheet.IsForeground)
                    await DeactivateSheetAsync(_activeSheet, cancellationToken);
                if (_activeSheet.IsShown)
                    await HideSheetSlotAsync(_activeSheet, cancellationToken);
            }

            _activeSheet = slot;
            await ShowSheetSlotAsync(slot, cancellationToken);
            await ActivateSheetAsync(slot, cancellationToken);
            LogTransitionCompleted(_logger, "ShowSheet", route.GetType().Name, null);
        }

        private async UniTask HideSheetCoreAsync(CancellationToken cancellationToken)
        {
            var active = _activeSheet;
            if (active == null)
                return;

            _activeSheet = null;
            if (active.IsForeground)
                await DeactivateSheetAsync(active, cancellationToken);
            if (active.IsShown)
                await HideSheetSlotAsync(active, cancellationToken);
            LogTransitionCompleted(_logger, "HideSheet", active.Route.GetType().Name, null);
        }

        private async UniTask UnregisterSheetCoreAsync(Route route, CancellationToken cancellationToken)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var slot = FindSheet(route.GetType()) ?? throw new InvalidOperationException($"ルート {route.GetType().Name} のシートは登録されていない");
            if (ReferenceEquals(_activeSheet, slot))
            {
                _activeSheet = null;
                if (slot.IsForeground)
                    await DeactivateSheetAsync(slot, cancellationToken);
                if (slot.IsShown)
                    await HideSheetSlotAsync(slot, cancellationToken);
            }

            _sheets.Remove(slot);
            await ReleaseSheetAsync(slot, cancellationToken);
            LogTransitionCompleted(_logger, "UnregisterSheet", route.GetType().Name, null);
        }

        private async UniTask ActivateSheetAsync(SheetSlot slot, CancellationToken cancellationToken)
        {
            var isFirstActivation = slot.ActivationCount == 0;
            slot.ActivationCount++;
            await InvokeEffectAsync(() => slot.Instance.Handler.ActivateAsync(slot.Route, new ScreenActivityContext(_navigation, isFirstActivation), cancellationToken));
            slot.IsForeground = true;
        }

        private async UniTask DeactivateSheetAsync(SheetSlot slot, CancellationToken cancellationToken)
        {
            await InvokeEffectAsync(() => slot.Instance.Handler.DeactivateAsync(cancellationToken));
            slot.IsForeground = false;
        }

        private async UniTask ShowSheetSlotAsync(SheetSlot slot, CancellationToken cancellationToken)
        {
            var presentation = slot.Instance.Presentation;
            if (presentation == null)
                return;

            await InvokeEffectAsync(() => presentation.ShowAsync(cancellationToken));
            slot.IsShown = true;
        }

        private async UniTask HideSheetSlotAsync(SheetSlot slot, CancellationToken cancellationToken)
        {
            var presentation = slot.Instance.Presentation;
            if (presentation == null)
                return;

            await InvokeEffectAsync(() => presentation.HideAsync(cancellationToken));
            slot.IsShown = false;
        }

        private async UniTask ReleaseSheetAsync(SheetSlot slot, CancellationToken cancellationToken)
        {
            await InvokeEffectAsync(() => slot.Instance.Handler.TerminateAsync(cancellationToken));
            slot.Instance.Lifetime.Dispose();
        }

        public async UniTask<TResult> InvokeAsync<TResult>(Route<TResult> route, CancellationToken cancellationToken = default)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var slot = new CallSlot(this, expectsResult: true);
            slot.ActivityContextFactory = (navigation, isFirst) => new ScreenActivityContext<TResult>(navigation, isFirst, new ScreenCall<TResult>(slot));
            var entry = await ExecuteAsync(() => PushCoreAsync(route, RouteEntryOperations.Invoke, slot, cancellationToken));
            slot.Entry = entry;

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(() => OnCallCancellationRequested(entry, slot));
                return (TResult)(await slot.Completion.Task)!;
            }

            return (TResult)(await slot.Completion.Task)!;
        }

        public async UniTask InvokeAsync(Route route, CancellationToken cancellationToken = default)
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
                    removed.Call?.CancelWait();
                }

                foreach (var slot in _sheets)
                {
                    if (slot.IsForeground)
                        await DeactivateSheetAsync(slot, cancellationToken);
                    await ReleaseSheetAsync(slot, cancellationToken);
                }

                _sheets.Clear();
                _activeSheet = null;
            });
        }

        public void PostPush(Route route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueuePosted(() => PushCoreAsync(route, RouteEntryOperations.Push, null, default));
        }

        public void PostReplace(Route route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueuePosted(() => ReplaceCoreAsync(route, default));
        }

        public void PostReset(Route route)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            EnqueuePosted(() => ResetCoreAsync(route, default));
        }

        public void PostBack() => EnqueuePosted(async () => await BackCoreAsync(default));

        // ---- 遷移の実行枠組み ----

        private async UniTask ExecuteAsync(Func<UniTask> operation)
        {
            EnsureCanStartOperation();
            await RunTransitionAsync(operation);
            await DrainPostedAsync();
        }

        private async UniTask<T> ExecuteAsync<T>(Func<UniTask<T>> operation)
        {
            EnsureCanStartOperation();
            var result = await RunTransitionAsync(operation);
            await DrainPostedAsync();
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

        private void EnqueuePosted(Func<UniTask> operation)
        {
            if (_shutdown)
                throw new ObjectDisposedException(nameof(ScreenNavigator));

            _postedOperations.Enqueue(operation);
            if (!_isTransitioning.Value && !_inLifecycleCallback && !_drainingPosted)
            {
                DrainPostedAsync().Forget();
            }
        }

        private async UniTask DrainPostedAsync()
        {
            if (_drainingPosted)
                return;

            _drainingPosted = true;
            try
            {
                while (_postedOperations.Count > 0)
                {
                    var posted = _postedOperations.Dequeue();
                    try
                    {
                        await RunTransitionAsync(posted);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "予約された画面遷移が失敗した");
                    }
                }
            }
            finally
            {
                _drainingPosted = false;
            }
        }

        private void EnsureCanStartOperation()
        {
            if (_shutdown)
                throw new ObjectDisposedException(nameof(ScreenNavigator));
            if (_isTransitioning.Value || _inLifecycleCallback)
            {
                throw new InvalidOperationException("遷移の実行中に別の遷移は始められない。ライフサイクルコールバックの中からは Post 系を使う");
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

        // ---- 遷移の核 ----

        private ScreenDefinition GetDefinition(Route route, RouteEntryOperations operation)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            var routeType = route.GetType();
            if (!_catalog.TryGetDefinition(routeType, out var definition))
            {
                throw new InvalidOperationException($"ルート {routeType.Name} はカタログに登録されていない");
            }

            if (definition.IsResultRoute && operation != RouteEntryOperations.Invoke)
            {
                throw new InvalidOperationException($"ルート {routeType.Name} は結果を返すため、Invoke で開く");
            }

            if (!definition.Operations.HasFlag(operation))
            {
                throw new InvalidOperationException($"ルート {routeType.Name} への {operation} は許可されていない");
            }

            return definition;
        }

        private async UniTask<ScreenEntry> PushCoreAsync(Route route, RouteEntryOperations operation, CallSlot? call, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, operation);

            var top = TopEntry;
            if (top != null)
                await ApplyCoverAsync(top, definition.LowerPolicy, cancellationToken);

            var entry = await AddTopAsync(definition, route, call, cancellationToken);
            LogTransitionCompleted(_logger, operation.ToString(), route.GetType().Name, null);
            return entry;
        }

        private async UniTask<ScreenEntry> AddTopAsync(ScreenDefinition definition, Route route, CallSlot? call, CancellationToken cancellationToken)
        {
            var entry = new ScreenEntry
            {
                Definition = definition,
                Route = route,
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

        private async UniTask ReplaceCoreAsync(Route route, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, RouteEntryOperations.Replace);

            if (_entries.Count > 0)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                if (removed.Call != null)
                    DeliverCallAfterRemoval(removed.Call, viaBack: false);
            }

            var top = TopEntry;
            if (top != null)
                await ApplyCoverAsync(top, definition.LowerPolicy, cancellationToken);

            await AddTopAsync(definition, route, null, cancellationToken);
            LogTransitionCompleted(_logger, nameof(RouteEntryOperations.Replace), route.GetType().Name, null);
        }

        private async UniTask ResetCoreAsync(Route route, CancellationToken cancellationToken)
        {
            var definition = GetDefinition(route, RouteEntryOperations.Reset);

            while (_entries.Count > 0)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                if (removed.Call != null)
                    DeliverCallAfterRemoval(removed.Call, viaBack: false);
            }

            await AddTopAsync(definition, route, null, cancellationToken);
            LogTransitionCompleted(_logger, nameof(RouteEntryOperations.Reset), route.GetType().Name, null);
        }

        private async UniTask<bool> BackCoreAsync(CancellationToken cancellationToken)
        {
            if (_entries.Count <= 1)
                return false;

            var removed = await RemoveTopCoreAsync(cancellationToken);
            await RevealTopAsync(cancellationToken);
            if (removed.Call != null)
                DeliverCallAfterRemoval(removed.Call, viaBack: true);
            LogTransitionCompleted(_logger, "Back", removed.Route.GetType().Name, null);
            return true;
        }

        private async UniTask ReloadCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry ?? throw new InvalidOperationException("履歴が空だ");

            if (top.IsForeground)
            {
                var instance = top.Instance!;
                await InvokeEffectAsync(() => instance.Handler.DeactivateAsync(cancellationToken));
                top.IsForeground = false;
            }

            if (top.IsShown)
                await HideEntryAsync(top, cancellationToken);

            top.SavedState = null;
            await ReleaseInstanceAsync(top, cancellationToken);
            top.ActivationCount = 0;

            await EnsureInstanceAsync(top, ScreenPreparationReason.Reload, cancellationToken);
            await ShowEntryAsync(top, cancellationToken);
            await ActivateEntryAsync(top, cancellationToken);
            LogTransitionCompleted(_logger, "Reload", top.Route.GetType().Name, null);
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

            top.AppliedLowerPolicy = null;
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
                    case LowerPresentationPolicy.Modal:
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

            entry.AppliedLowerPolicy = policy;
        }

        // ---- インスタンスの生成と解放 ----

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
                    entry.Instance = await CreateInstanceAsync(definition, registerAsSingle: true, cancellationToken);
                }
            }

            var instance = entry.Instance!;
            if (!ReferenceEquals(instance.BoundEntry, entry))
            {
                var context = new ScreenPreparationContext(entry.SavedState, reason);
                entry.SavedState = null;
                await InvokeEffectAsync(() => instance.Handler.PrepareAsync(entry.Route, context, cancellationToken));
                instance.BoundEntry = entry;
            }
        }

        private async UniTask<ScreenInstance> CreateInstanceAsync(ScreenDefinition definition, bool registerAsSingle, CancellationToken cancellationToken)
        {
            var lifetime = new ScreenLifetime();
            var created = await InvokeEffectAsync(() => definition.Factory(new ScreenCreationContext(lifetime), cancellationToken));
            if (created == null)
            {
                lifetime.Dispose();
                throw new InvalidOperationException($"ルート {definition.RouteType.Name} のファクトリが画面を返さなかった");
            }

            var instance = new ScreenInstance
            {
                Definition = definition,
                Handler = created.Handler,
                Presentation = created.Presentation,
                Lifetime = lifetime,
            };

            await InvokeEffectAsync(() => instance.Handler.InitializeAsync(new ScreenInitializationContext(lifetime), cancellationToken));

            if (registerAsSingle && definition.InstancePolicy == ScreenInstancePolicy.Single)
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

            if (instance.Definition.InstancePolicy == ScreenInstancePolicy.Single)
            {
                _singleInstances.Remove(instance.Definition);
            }

            await InvokeEffectAsync(() => instance.Handler.TerminateAsync(cancellationToken));
            instance.Lifetime.Dispose();
        }

        // ---- ライフサイクルの呼び出し ----

        private async UniTask ActivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            var isFirstActivation = entry.ActivationCount == 0;
            entry.ActivationCount++;

            var context = entry.Call?.ActivityContextFactory != null ? entry.Call.ActivityContextFactory(_navigation, isFirstActivation) : new ScreenActivityContext(_navigation, isFirstActivation);

            await InvokeEffectAsync(() => instance.Handler.ActivateAsync(entry.Route, context, cancellationToken));
            entry.IsForeground = true;
        }

        private async UniTask DeactivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            await InvokeEffectAsync(() => instance.Handler.DeactivateAsync(cancellationToken));
            entry.IsForeground = false;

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

        // ---- 結果を返す呼び出し ----

        private void DeliverCallAfterRemoval(CallSlot slot, bool viaBack)
        {
            if (slot.IsCompleted)
            {
                if (slot.HasResult)
                    slot.DeliverResult();
                else
                    slot.CancelWait();
                return;
            }

            if (!viaBack || slot.ExpectsResult)
                slot.CancelWait();
            else
                slot.DeliverResult();
        }

        private void OnCallCancellationRequested(ScreenEntry entry, CallSlot slot)
        {
            if (slot.IsCompleted)
                return;
            slot.MarkDismissed();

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
                _postedOperations.Enqueue(() => CloseCallCoreAsync(entry, slot, default));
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

            if (slot.HasResult)
                slot.DeliverResult();
            else
                slot.CancelWait();

            LogCallClosed(_logger, entry.Route.GetType().Name, null);
        }

        // ---- 内部の型 ----

        private sealed class SheetSlot
        {
            public ScreenDefinition Definition { get; set; } = null!;
            public Route Route { get; set; } = null!;
            public ScreenInstance Instance { get; set; } = null!;
            public bool IsForeground { get; set; }
            public bool IsShown { get; set; }
            public int ActivationCount { get; set; }
        }

        private sealed class ScreenEntry
        {
            public ScreenDefinition Definition { get; set; } = null!;
            public Route Route { get; set; } = null!;
            public CallSlot? Call { get; set; }
            public ScreenInstance? Instance { get; set; }
            public object? SavedState { get; set; }
            public bool IsForeground { get; set; }
            public bool IsShown { get; set; }
            public int ActivationCount { get; set; }
            public LowerPresentationPolicy? AppliedLowerPolicy { get; set; }
        }

        private sealed class ScreenInstance
        {
            public ScreenDefinition Definition { get; set; } = null!;
            public IScreenHandler Handler { get; set; } = null!;
            public IScreenPresentation? Presentation { get; set; }
            public ScreenLifetime Lifetime { get; set; } = null!;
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

            public ScreenEntry Entry { get; set; } = null!;

            public Func<IScreenNavigation, bool, ScreenActivityContext>? ActivityContextFactory { get; set; }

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

            void ICallControl.Dismiss()
            {
                if (IsCompleted)
                    throw new InvalidOperationException("この呼び出しは既に完了している");

                MarkDismissed();
                _navigator.RequestCallClose(Entry, this);
            }

            public void MarkDismissed()
            {
                IsCompleted = true;
                HasResult = false;
                Result = null;
            }

            public void DeliverResult() => Completion.TrySetResult(Result);

            public void CancelWait() => Completion.TrySetCanceled();

            public void TrySetException(Exception exception) => Completion.TrySetException(exception);
        }

        private sealed class BoundNavigation : IScreenNavigation
        {
            private readonly ScreenNavigator _navigator;

            public BoundNavigation(ScreenNavigator navigator) => _navigator = navigator;

            public UniTask PushAsync(Route route, CancellationToken cancellationToken = default) => _navigator.PushAsync(route, cancellationToken);

            public UniTask ReplaceAsync(Route route, CancellationToken cancellationToken = default) => _navigator.ReplaceAsync(route, cancellationToken);

            public UniTask ResetAsync(Route route, CancellationToken cancellationToken = default) => _navigator.ResetAsync(route, cancellationToken);

            public UniTask BackAsync(CancellationToken cancellationToken = default) => _navigator.BackAsync(cancellationToken);

            public UniTask<TResult> InvokeAsync<TResult>(Route<TResult> route, CancellationToken cancellationToken = default) => _navigator.InvokeAsync(route, cancellationToken);

            public UniTask InvokeAsync(Route route, CancellationToken cancellationToken = default) => _navigator.InvokeAsync(route, cancellationToken);

            public void PostPush(Route route) => _navigator.PostPush(route);

            public void PostReplace(Route route) => _navigator.PostReplace(route);

            public void PostReset(Route route) => _navigator.PostReset(route);

            public void PostBack() => _navigator.PostBack();
        }
    }
}
