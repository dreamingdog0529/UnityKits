using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;

namespace UnityKits.Navigation
{
    public sealed class ScreenNavigator : IScreenNavigator, IUniTaskAsyncDisposable
    {
        private const int MinimumEntriesForPop = 2;
        private const int LogEventTransitionCompleted = 1;
        private const int LogEventCallClosed = 2;

        private static readonly Action<ILogger, string, string, Exception?> _logTransitionCompleted = LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(LogEventTransitionCompleted, nameof(ScreenNavigator)), "Screen transition {Operation} completed for {ScreenRoute}.");

        private static readonly Action<ILogger, string, Exception?> _logCallClosed = LoggerMessage.Define<string>(LogLevel.Debug, new EventId(LogEventCallClosed, nameof(ScreenNavigator)), "Screen call closed for {ScreenRoute}.");

        private readonly IReadOnlyDictionary<Type, ScreenRegistration> _registrations;
        private readonly ILogger<ScreenNavigator> _logger;
        private readonly List<ScreenEntry> _entries = new();
        private readonly Queue<Func<UniTask>> _pendingCallCloses = new();
        private readonly ReactiveProperty<bool> _isTransitioning = new(false);
        private bool _inLifecycleCallback;
        private bool _drainingPendingCloses;
        private bool _disposed;

        public ScreenNavigator(IEnumerable<ScreenRegistration> screens, ILogger<ScreenNavigator>? logger = null)
        {
            if (screens is null)
                throw new ArgumentNullException(nameof(screens));

            _logger = logger ?? NullLogger<ScreenNavigator>.Instance;
            _registrations = BuildRegistrationMap(screens);
        }

        public ScreenNavigator(IEnumerable<ScreenLifetimeScope> templates, ILogger<ScreenNavigator>? logger = null)
            : this(ConvertTemplates(templates), logger) { }

        public int Count => _entries.Count;

        public bool CanGoBack => _entries.Count >= MinimumEntriesForPop;

        public ScreenRoute? Current => _entries.Count > 0 ? _entries[^1].Route : null;

        public IReadOnlyList<ScreenRoute> Stack
        {
            get
            {
                var snapshot = new ScreenRoute[_entries.Count];
                for (var i = 0; i < _entries.Count; i++)
                {
                    snapshot[i] = _entries[i].Route;
                }

                return snapshot;
            }
        }

        public ReadOnlyReactiveProperty<bool> IsTransitioning => _isTransitioning;

        private ScreenEntry? TopEntry => _entries.Count > 0 ? _entries[^1] : null;

        public async UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            await ExecuteAsync(() => PushCoreAsync(route, call: null, "Push", cancellationToken));
        }

        public UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            return ExecuteAsync(() => ReplaceCoreAsync(route, cancellationToken));
        }

        public UniTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            return ExecuteAsync(() => ResetCoreAsync(route, cancellationToken));
        }

        public UniTask PopAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(async () =>
            {
                if (!await PopCoreAsync(cancellationToken))
                {
                    throw new InvalidOperationException("Cannot pop: there is no previous screen.");
                }
            });

        public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => PopCoreAsync(cancellationToken));

        public UniTask TrimHistoryAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => ClearHistoryCoreAsync(cancellationToken));

        public async UniTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            cancellationToken.ThrowIfCancellationRequested();

            var slot = new CallSlot(this);
            var entry = await ExecuteAsync(() => PushCoreAsync(route, slot, "Call", cancellationToken));
            slot.Entry = entry;

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(() => OnCallCancellationRequested(entry, slot));
                await slot.Completion.Task;
                return;
            }

            await slot.Completion.Task;
        }

        public async UniTask<ScreenResult<TResult>> CallAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            cancellationToken.ThrowIfCancellationRequested();

            var slot = new CallSlot(this) { OutcomeFactory = (hasValue, value) => hasValue ? ScreenResult<TResult>.FromValue((TResult)value!) : ScreenResult<TResult>.None };
            var entry = await ExecuteAsync(() => PushCoreAsync(route, slot, "Call", cancellationToken));
            slot.Entry = entry;

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(() => OnCallCancellationRequested(entry, slot));
                return (ScreenResult<TResult>)(await slot.Completion.Task)!;
            }

            return (ScreenResult<TResult>)(await slot.Completion.Task)!;
        }

        public UniTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => HandleBackInputCoreAsync(cancellationToken));

        public async UniTask DisposeAsync()
        {
            if (_disposed)
                return;

            _disposed = true;
            _pendingCallCloses.Clear();

            try
            {
                if (_entries.Count > 0)
                {
                    await RunTransitionAsync(async () =>
                    {
                        while (_entries.Count > 0)
                        {
                            var removed = await RemoveTopCoreAsync(CancellationToken.None);
                            removed.Call?.DeliverOutcome();
                        }
                    });
                }
            }
            finally
            {
                _isTransitioning.Dispose();
            }
        }

        private static IEnumerable<ScreenRegistration> ConvertTemplates(IEnumerable<ScreenLifetimeScope> templates)
        {
            if (templates is null)
                throw new ArgumentNullException(nameof(templates));

            var registrations = new List<ScreenRegistration>();
            foreach (var template in templates)
            {
                if (template == null)
                    throw new ArgumentException("The screen template collection cannot contain null elements.", nameof(templates));

                registrations.Add(ScreenRegistration.FromScope(template));
            }

            return registrations;
        }

        private static Dictionary<Type, ScreenRegistration> BuildRegistrationMap(IEnumerable<ScreenRegistration> screens)
        {
            var map = new Dictionary<Type, ScreenRegistration>();
            foreach (var registration in screens)
            {
                if (registration is null)
                    throw new ArgumentException("The screen registration collection cannot contain null elements.", nameof(screens));

                var routeType = registration.RouteType;
                if (map.ContainsKey(routeType))
                {
                    throw new InvalidOperationException($"Screen route '{routeType.Name}' is already registered.");
                }

                map.Add(routeType, registration);
            }

            return map;
        }

        private static bool IsResultRoute(Type routeType)
        {
            for (var type = routeType; type is not null; type = type.BaseType)
            {
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ScreenRoute<>))
                    return true;
            }

            return false;
        }

        private async UniTask ExecuteAsync(Func<UniTask> operation)
        {
            EnsureCanStartOperation();
            await RunTransitionAsync(operation);
            await DrainPendingClosesAsync();
        }

        private async UniTask<T> ExecuteAsync<T>(Func<UniTask<T>> operation)
        {
            EnsureCanStartOperation();
            var result = await RunTransitionAsync(operation);
            await DrainPendingClosesAsync();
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

        private async UniTask DrainPendingClosesAsync()
        {
            if (_drainingPendingCloses)
                return;

            _drainingPendingCloses = true;
            try
            {
                while (_pendingCallCloses.Count > 0 && !_disposed)
                {
                    var closeOperation = _pendingCallCloses.Dequeue();
                    await RunTransitionAsync(closeOperation);
                }
            }
            finally
            {
                _drainingPendingCloses = false;
            }
        }

        private void EnsureCanStartOperation()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ScreenNavigator));
            if (_isTransitioning.Value || _inLifecycleCallback)
            {
                throw new InvalidOperationException("Cannot start a screen transition while another transition or lifecycle callback is in progress.");
            }
        }

        private async UniTask InvokeLifecycleAsync(Func<UniTask> callback)
        {
            _inLifecycleCallback = true;
            try
            {
                await callback();
            }
            finally
            {
                _inLifecycleCallback = false;
            }
        }

        private async UniTask<T> InvokeLifecycleAsync<T>(Func<UniTask<T>> callback)
        {
            _inLifecycleCallback = true;
            try
            {
                return await callback();
            }
            finally
            {
                _inLifecycleCallback = false;
            }
        }

        private ScreenRegistration GetRegistration(ScreenRoute route, bool allowResultRoute)
        {
            var routeType = route.GetType();
            if (!allowResultRoute && IsResultRoute(routeType))
            {
                throw new ArgumentException($"Screen route '{routeType.Name}' returns a result and must be opened with CallAsync.", nameof(route));
            }

            if (!_registrations.TryGetValue(routeType, out var registration))
            {
                throw new InvalidOperationException($"Screen route '{routeType.Name}' is not registered.");
            }

            return registration;
        }

        private async UniTask<ScreenEntry> PushCoreAsync(ScreenRoute route, CallSlot? call, string operationName, CancellationToken cancellationToken)
        {
            var registration = GetRegistration(route, allowResultRoute: call is not null);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            try
            {
                var top = TopEntry;
                if (top is not null)
                {
                    await ApplyCoverAsync(top, created.Screen.LowerScreenPolicy, cancellationToken);
                }

                var entry = new ScreenEntry(registration, route, call) { Instance = created };
                if (call is not null)
                {
                    call.Entry = entry;
                }

                _entries.Add(entry);
                committed = true;

                created.Screen.Bind(this, route, call);
                await InvokeLifecycleAsync(() => created.Screen.EnterInternalAsync(route, new ScreenEnterContext(isHistoryReturn: false, restoredState: null), cancellationToken));
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, operationName, route.GetType().Name, null);
                return entry;
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }

                throw;
            }
        }

        private async UniTask ReplaceCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var registration = GetRegistration(route, allowResultRoute: false);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            try
            {
                if (_entries.Count > 0)
                {
                    var removed = await RemoveTopCoreAsync(cancellationToken);
                    if (removed.Call is not null)
                    {
                        DeliverCallAfterRemoval(removed.Call);
                    }
                }

                var top = TopEntry;
                if (top is not null)
                {
                    await ApplyCoverAsync(top, created.Screen.LowerScreenPolicy, cancellationToken);
                }

                var entry = new ScreenEntry(registration, route, call: null) { Instance = created };
                _entries.Add(entry);
                committed = true;

                created.Screen.Bind(this, route, callControl: null);
                await InvokeLifecycleAsync(() => created.Screen.EnterInternalAsync(route, new ScreenEnterContext(isHistoryReturn: false, restoredState: null), cancellationToken));
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, "Replace", route.GetType().Name, null);
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }

                throw;
            }
        }

        private async UniTask ResetCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var registration = GetRegistration(route, allowResultRoute: false);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            try
            {
                while (_entries.Count > 0)
                {
                    var removed = await RemoveTopCoreAsync(cancellationToken);
                    if (removed.Call is not null)
                    {
                        DeliverCallAfterRemoval(removed.Call);
                    }
                }

                var entry = new ScreenEntry(registration, route, call: null) { Instance = created };
                _entries.Add(entry);
                committed = true;

                created.Screen.Bind(this, route, callControl: null);
                await InvokeLifecycleAsync(() => created.Screen.EnterInternalAsync(route, new ScreenEnterContext(isHistoryReturn: false, restoredState: null), cancellationToken));
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, "Reset", route.GetType().Name, null);
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }

                throw;
            }
        }

        private async UniTask<bool> PopCoreAsync(CancellationToken cancellationToken)
        {
            if (_entries.Count < MinimumEntriesForPop)
                return false;

            var removed = await RemoveTopCoreAsync(cancellationToken);
            await RevealTopAsync(cancellationToken);
            if (removed.Call is not null)
            {
                DeliverCallAfterRemoval(removed.Call);
            }

            _logTransitionCompleted(_logger, "Pop", removed.Route.GetType().Name, null);
            return true;
        }

        private async UniTask ClearHistoryCoreAsync(CancellationToken cancellationToken)
        {
            while (_entries.Count >= MinimumEntriesForPop)
            {
                var entry = _entries[0];
                if (entry.IsShown)
                {
                    await HideEntryAsync(entry, cancellationToken);
                }

                _entries.RemoveAt(0);
                await ReleaseInstanceAsync(entry, cancellationToken);
                if (entry.Call is not null)
                {
                    DeliverCallAfterRemoval(entry.Call);
                }
            }
        }

        private async UniTask<bool> HandleBackInputCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top is null)
                return false;

            if (top.Instance is { } instance)
            {
                var result = await InvokeLifecycleAsync(() => instance.Screen.OnBackAsync(cancellationToken));
                if (result == BackHandling.Handled)
                    return true;
            }

            if (await PopCoreAsync(cancellationToken))
                return true;

            if (top.Call is not null)
            {
                var removed = await RemoveTopCoreAsync(cancellationToken);
                DeliverCallAfterRemoval(removed.Call!);
                _logTransitionCompleted(_logger, "Pop", removed.Route.GetType().Name, null);
                return true;
            }

            return false;
        }

        private async UniTask<ScreenEntry> RemoveTopCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry ?? throw new InvalidOperationException("The screen stack is empty.");

            if (top.IsForeground)
            {
                await DeactivateEntryAsync(top, captureState: false, cancellationToken);
            }

            if (top.IsShown)
            {
                await HideEntryAsync(top, cancellationToken);
            }

            _entries.RemoveAt(_entries.Count - 1);
            await ReleaseInstanceAsync(top, cancellationToken);
            return top;
        }

        private async UniTask RevealTopAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top is null)
                return;

            if (top.Instance is null)
            {
                var created = await InvokeLifecycleAsync(() => top.Registration.CreateAsync(cancellationToken));
                top.Instance = created;
                var restoredState = top.SavedState;
                top.SavedState = null;

                created.Screen.Bind(this, top.Route, top.Call);
                await InvokeLifecycleAsync(() => created.Screen.EnterInternalAsync(top.Route, new ScreenEnterContext(isHistoryReturn: true, restoredState), cancellationToken));
            }
            else
            {
                top.SavedState = null;
            }

            var presentation = top.Instance.Presentation;
            if (presentation is not null)
            {
                presentation.SetInputBlocked(false);
                if (!top.IsShown)
                {
                    await ShowEntryAsync(top, cancellationToken);
                }
            }

            await ActivateEntryAsync(top, cancellationToken);
        }

        private async UniTask ApplyCoverAsync(ScreenEntry entry, LowerScreenPolicy policy, CancellationToken cancellationToken)
        {
            if (entry.IsForeground)
            {
                await DeactivateEntryAsync(entry, captureState: true, cancellationToken);
            }

            var presentation = entry.Instance?.Presentation;
            if (presentation is not null)
            {
                switch (policy)
                {
                    case LowerScreenPolicy.KeepVisible:
                        if (!entry.IsShown)
                        {
                            await ShowEntryAsync(entry, cancellationToken);
                        }

                        presentation.SetInputBlocked(true);
                        break;
                    case LowerScreenPolicy.Hide:
                    case LowerScreenPolicy.Release:
                        if (entry.IsShown)
                        {
                            await HideEntryAsync(entry, cancellationToken);
                        }

                        presentation.SetInputBlocked(false);
                        break;
                }
            }

            if (policy == LowerScreenPolicy.Release)
            {
                await ReleaseInstanceAsync(entry, cancellationToken);
            }
        }

        private async UniTask ReleaseInstanceAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance;
            if (instance is null)
                return;

            entry.Instance = null;
            try
            {
                await InvokeLifecycleAsync(() => instance.Screen.OnExitAsync(cancellationToken));
            }
            finally
            {
                instance.Teardown();
            }
        }

        private async UniTask ActivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            await InvokeLifecycleAsync(() => instance.Screen.OnActivateAsync(cancellationToken));
            entry.IsForeground = true;
        }

        private async UniTask DeactivateEntryAsync(ScreenEntry entry, bool captureState, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            await InvokeLifecycleAsync(() => instance.Screen.OnDeactivateAsync(cancellationToken));
            entry.IsForeground = false;

            if (!captureState)
                return;

            var captured = instance.Screen.CaptureState();
            if (captured is not null)
            {
                entry.SavedState = captured;
            }
        }

        private async UniTask ShowEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var presentation = entry.Instance?.Presentation;
            if (presentation is null)
                return;

            await InvokeLifecycleAsync(() => presentation.ShowAsync(cancellationToken));
            entry.IsShown = true;
        }

        private async UniTask HideEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var presentation = entry.Instance?.Presentation;
            if (presentation is null)
                return;

            await InvokeLifecycleAsync(() => presentation.HideAsync(cancellationToken));
            entry.IsShown = false;
        }

        private static void DeliverCallAfterRemoval(CallSlot slot)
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
                throw new InvalidOperationException("A screen call can only be completed while it is the top screen.");
            }

            if (_isTransitioning.Value || _inLifecycleCallback)
            {
                _pendingCallCloses.Enqueue(() => CloseCallCoreAsync(entry, slot, CancellationToken.None));
                return;
            }

            CloseCallAndObserveAsync(entry, slot).Forget();
        }

        private async UniTaskVoid CloseCallAndObserveAsync(ScreenEntry entry, CallSlot slot)
        {
            try
            {
                await ExecuteAsync(() => CloseCallCoreAsync(entry, slot, CancellationToken.None));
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

            DeliverCallAfterRemoval(slot);
            _logCallClosed(_logger, entry.Route.GetType().Name, null);
        }

        private sealed class ScreenEntry
        {
            public ScreenEntry(ScreenRegistration registration, ScreenRoute route, CallSlot? call)
            {
                Registration = registration;
                Route = route;
                Call = call;
            }

            public ScreenRegistration Registration { get; }

            public ScreenRoute Route { get; }

            public CallSlot? Call { get; }

            public CreatedScreenInstance? Instance { get; set; }

            public object? SavedState { get; set; }

            public bool IsForeground { get; set; }

            public bool IsShown { get; set; }
        }

        private sealed class CallSlot : ICallControl
        {
            private readonly ScreenNavigator _navigator;

            public CallSlot(ScreenNavigator navigator) => _navigator = navigator;

            public UniTaskCompletionSource<object?> Completion { get; } = new();

            public Func<bool, object?, object?>? OutcomeFactory { get; set; }

            public bool CallerCancellationRequested { get; private set; }

            public ScreenEntry Entry { get; set; } = null!;

            public bool IsCompleted { get; private set; }

            public bool HasValue { get; private set; }

            public object? Value { get; private set; }

            bool ICallControl.IsCompleted => IsCompleted;

            void ICallControl.Complete(object? result)
            {
                if (IsCompleted)
                    throw new InvalidOperationException("This screen call has already completed.");

                IsCompleted = true;
                HasValue = true;
                Value = result;
                _navigator.RequestCallClose(Entry, this);
            }

            void ICallControl.Dismiss()
            {
                if (IsCompleted)
                    throw new InvalidOperationException("This screen call has already completed.");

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
                HasValue = false;
                Value = null;
            }

            public void DeliverOutcome() => Completion.TrySetResult(OutcomeFactory is not null ? OutcomeFactory(HasValue, Value) : Value);

            public void CancelWait() => Completion.TrySetCanceled();

            public void TrySetException(Exception exception) => Completion.TrySetException(exception);
        }
    }
}
