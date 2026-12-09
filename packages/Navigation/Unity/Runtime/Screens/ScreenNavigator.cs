using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.Navigation
{
    public sealed class ScreenNavigator : IScreenNavigator, IAsyncDisposable
    {
        private const int MinimumEntriesForPop = 2;
        private const int LogEventTransitionCompleted = 1;
        private const int LogEventCallClosed = 2;

        private static readonly Action<ILogger, string, string, Exception?> _logTransitionCompleted =
            LoggerMessage.Define<string, string>(
                LogLevel.Debug,
                new EventId(LogEventTransitionCompleted, nameof(ScreenNavigator)),
                "Screen transition {Operation} completed for {ScreenRoute}."
            );

        private static readonly Action<ILogger, string, Exception?> _logCallClosed = LoggerMessage.Define<string>(
            LogLevel.Debug,
            new EventId(LogEventCallClosed, nameof(ScreenNavigator)),
            "Screen call closed for {ScreenRoute}."
        );

        private readonly Dictionary<Type, ScreenRegistration> _registrations;
        private readonly ILogger<ScreenNavigator> _logger;
        private readonly List<ScreenEntry> _entries = new();
        private readonly Queue<PendingCallClose> _pendingCallCloses = new();
        private int _stackVersion;
        private int _notifiedStackVersion;
        private bool _isTransitioning;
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

        public static ScreenNavigatorBuilder Create() => new();

        public int Count => _entries.Count;

        public bool CanGoBack => _entries.Count >= MinimumEntriesForPop;

        public ScreenRoute? Current => _entries.Count > 0 ? _entries[^1].Route : null;

        public IReadOnlyList<ScreenRoute> Stack => CreateStackSnapshot();

        public bool IsTransitioning => _isTransitioning;

        public event Action<bool>? IsTransitioningChanged;

        public event Action<IReadOnlyList<ScreenRoute>>? StackChanged;

        public event Action<ScreenTransitionEvent>? TransitionCompleted;

        private ScreenEntry? TopEntry => _entries.Count > 0 ? _entries[^1] : null;

        public async ValueTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            await ExecuteAsync(() => PushCoreAsync(route, call: null, "Push", cancellationToken));
        }

        public ValueTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            return ExecuteAsync(() => ReplaceCoreAsync(route, cancellationToken));
        }

        public ValueTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            return ExecuteAsync(() => ResetCoreAsync(route, cancellationToken));
        }

        public ValueTask PopAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(async () =>
            {
                if (!await PopCoreAsync(cancellationToken))
                {
                    throw new InvalidOperationException("Cannot pop: there is no previous screen.");
                }
            });

        public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(() => PopCoreAsync(cancellationToken));

        public ValueTask PopToAsync<TRoute>(CancellationToken cancellationToken = default)
            where TRoute : ScreenRoute =>
            ExecuteAsync(async () =>
            {
                if (!await PopToCoreAsync<TRoute>(cancellationToken))
                {
                    throw new InvalidOperationException(
                        $"Cannot pop to screen '{typeof(TRoute).Name}': it was not found in the screen stack."
                    );
                }
            });

        public ValueTask<bool> TryPopToAsync<TRoute>(CancellationToken cancellationToken = default)
            where TRoute : ScreenRoute => ExecuteAsync(() => PopToCoreAsync<TRoute>(cancellationToken));

        public ValueTask ClearAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(() => ClearAllCoreAsync(cancellationToken));

        public ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(() => ClearHistoryCoreAsync(cancellationToken));

        public async ValueTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default)
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            cancellationToken.ThrowIfCancellationRequested();

            var slot = new CallSlot(this);
            var entry = await ExecuteAsync(() => PushCoreAsync(route, slot, "Call", cancellationToken));

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(
                    () => OnCallCancellationRequested(entry, slot, cancellationToken),
                    useSynchronizationContext: true
                );
                await slot.Completion.Task;
                return;
            }

            await slot.Completion.Task;
        }

        public async ValueTask<ScreenResult<TResult>> CallAsync<TResult>(
            ScreenRoute<TResult> route,
            CancellationToken cancellationToken = default
        )
        {
            if (route is null)
                throw new ArgumentNullException(nameof(route));

            cancellationToken.ThrowIfCancellationRequested();

            var slot = new CallSlot(this)
            {
                OutcomeFactory = (hasValue, value) =>
                    hasValue ? ScreenResult<TResult>.FromValue((TResult)value!) : ScreenResult<TResult>.None,
            };
            var entry = await ExecuteAsync(() => PushCoreAsync(route, slot, "Call", cancellationToken));

            if (cancellationToken.CanBeCanceled)
            {
                using var registration = cancellationToken.Register(
                    () => OnCallCancellationRequested(entry, slot, cancellationToken),
                    useSynchronizationContext: true
                );
                return (ScreenResult<TResult>)(await slot.Completion.Task)!;
            }

            return (ScreenResult<TResult>)(await slot.Completion.Task)!;
        }

        public ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
            ExecuteAsync(() => HandleBackInputCoreAsync(cancellationToken));

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;

            _disposed = true;
            List<PendingCallClose>? abandonedCloses = null;
            while (_pendingCallCloses.Count > 0)
            {
                var pending = _pendingCallCloses.Dequeue();
                if (!_entries.Contains(pending.Entry))
                {
                    (abandonedCloses ??= new List<PendingCallClose>()).Add(pending);
                }
            }

            if (abandonedCloses is not null)
            {
                foreach (var pending in abandonedCloses)
                {
                    DeliverCallAfterRemoval(pending.Slot);
                }
            }

            List<Exception>? exceptions = null;
            if (_entries.Count > 0)
            {
                var initialStackVersion = _stackVersion;
                SetIsTransitioningSafe(true);
                try
                {
                    while (_entries.Count > 0)
                    {
                        var entry = _entries[^1];
                        try
                        {
                            var removed = await RemoveTopCoreAsync(CancellationToken.None);
                            if (removed.Call is not null)
                            {
                                DeliverCallAfterRemoval(removed.Call);
                            }
                        }
                        catch (Exception exception)
                        {
                            (exceptions ??= new List<Exception>()).Add(exception);
                            if (_entries.Count > 0 && ReferenceEquals(_entries[^1], entry))
                            {
                                RemoveEntryAt(_entries.Count - 1);
                                try
                                {
                                    await ReleaseInstanceAsync(entry, CancellationToken.None);
                                }
                                catch (Exception releaseException)
                                {
                                    exceptions.Add(releaseException);
                                }
                            }

                            if (entry.Call is not null)
                            {
                                DeliverCallAfterRemoval(entry.Call);
                            }
                        }
                    }
                }
                finally
                {
                    SetIsTransitioningSafe(false);
                    if (_stackVersion != initialStackVersion)
                    {
                        NotifyStackChangedIfMutatedSafe();
                    }

                    ClearEventHandlers();
                }
            }
            else
            {
                ClearEventHandlers();
            }

            ThrowCapturedExceptions(exceptions);
        }

        private static Dictionary<Type, ScreenRegistration> BuildRegistrationMap(
            IEnumerable<ScreenRegistration> screens
        )
        {
            var map = new Dictionary<Type, ScreenRegistration>();
            foreach (var registration in screens)
            {
                if (registration is null)
                {
                    throw new ArgumentException(
                        "The screen registration collection cannot contain null elements.",
                        nameof(screens)
                    );
                }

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

        private static void ThrowCapturedExceptions(List<Exception>? exceptions)
        {
            if (exceptions is null || exceptions.Count == 0)
                return;

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
        }

        private void AddEntry(ScreenEntry entry)
        {
            _entries.Add(entry);
            _stackVersion++;
        }

        private void RemoveEntryAt(int index)
        {
            _entries.RemoveAt(index);
            _stackVersion++;
        }

        private void ClearEventHandlers()
        {
            IsTransitioningChanged = null;
            StackChanged = null;
            TransitionCompleted = null;
        }

        private async ValueTask ExecuteAsync(Func<ValueTask> operation)
        {
            EnsureCanStartOperation();
            try
            {
                await RunTransitionAsync(operation);
            }
            finally
            {
                if (!_disposed && _pendingCallCloses.Count > 0)
                {
                    await DrainPendingClosesAsync();
                }
            }
        }

        private async ValueTask<T> ExecuteAsync<T>(Func<ValueTask<T>> operation)
        {
            EnsureCanStartOperation();
            try
            {
                return await RunTransitionAsync(operation);
            }
            finally
            {
                if (!_disposed && _pendingCallCloses.Count > 0)
                {
                    await DrainPendingClosesAsync();
                }
            }
        }

        private async ValueTask RunTransitionAsync(Func<ValueTask> operation)
        {
            var succeeded = false;
            try
            {
                SetIsTransitioning(true);
                await operation();
                succeeded = true;
            }
            finally
            {
                if (succeeded)
                {
                    SetIsTransitioning(false);
                }
                else
                {
                    SetIsTransitioningSafe(false);
                }
            }
        }

        private async ValueTask<T> RunTransitionAsync<T>(Func<ValueTask<T>> operation)
        {
            var succeeded = false;
            try
            {
                SetIsTransitioning(true);
                var result = await operation();
                succeeded = true;
                return result;
            }
            finally
            {
                if (succeeded)
                {
                    SetIsTransitioning(false);
                }
                else
                {
                    SetIsTransitioningSafe(false);
                }
            }
        }

        private void SetIsTransitioning(bool value)
        {
            if (_isTransitioning == value)
                return;

            _isTransitioning = value;
            IsTransitioningChanged?.Invoke(value);
        }

        private void SetIsTransitioningSafe(bool value)
        {
            try
            {
                SetIsTransitioning(value);
            }
            catch { }
        }

        private void NotifyStackChanged()
        {
            _notifiedStackVersion = _stackVersion;
            if (StackChanged is { } handler)
            {
                handler.Invoke(CreateStackSnapshot());
            }
        }

        private void NotifyStackChangedSafe()
        {
            try
            {
                NotifyStackChanged();
            }
            catch
            {
                // 遷移失敗時のスタック同期通知例外で元の例外を覆い隠さない
            }
        }

        private void NotifyStackChangedIfMutatedSafe()
        {
            if (_stackVersion != _notifiedStackVersion)
            {
                NotifyStackChangedSafe();
            }
        }

        private void NotifyTransitionCompleted(NavigationMode mode, ScreenRoute? from, ScreenRoute? to)
        {
            TransitionCompleted?.Invoke(new ScreenTransitionEvent(mode, from, to, _entries.Count));
        }

        private ScreenRoute[] CreateStackSnapshot()
        {
            if (_entries.Count == 0)
                return Array.Empty<ScreenRoute>();

            var snapshot = new ScreenRoute[_entries.Count];
            for (var i = 0; i < _entries.Count; i++)
            {
                snapshot[i] = _entries[i].Route;
            }

            return snapshot;
        }

        private async ValueTask DrainPendingClosesAsync()
        {
            if (_drainingPendingCloses)
                return;

            _drainingPendingCloses = true;
            try
            {
                while (_pendingCallCloses.Count > 0 && !_disposed)
                {
                    var pending = _pendingCallCloses.Dequeue();
                    try
                    {
                        await RunTransitionAsync(() =>
                            CloseCallCoreAsync(pending.Entry, pending.Slot, CancellationToken.None)
                        );
                    }
                    catch (Exception exception)
                    {
                        pending.Slot.TrySetException(exception);
                    }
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
            if (_isTransitioning || _inLifecycleCallback)
            {
                throw new InvalidOperationException(
                    "Cannot start a screen transition while another transition or lifecycle callback is in progress."
                );
            }
        }

        private async ValueTask InvokeLifecycleAsync(Func<ValueTask> callback)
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

        private async ValueTask<T> InvokeLifecycleAsync<T>(Func<ValueTask<T>> callback)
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
                throw new ArgumentException(
                    $"Screen route '{routeType.Name}' returns a result and must be opened with CallAsync.",
                    nameof(route)
                );
            }

            if (!_registrations.TryGetValue(routeType, out var registration))
            {
                throw new InvalidOperationException($"Screen route '{routeType.Name}' is not registered.");
            }

            return registration;
        }

        private async ValueTask<ScreenEntry> PushCoreAsync(
            ScreenRoute route,
            CallSlot? call,
            string operationName,
            CancellationToken cancellationToken
        )
        {
            var registration = GetRegistration(route, allowResultRoute: call is not null);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            var previousRoute = TopEntry?.Route;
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

                AddEntry(entry);
                committed = true;

                created.Screen.Bind(this, route, call);
                await InvokeLifecycleAsync(() =>
                    created.Screen.EnterInternalAsync(
                        route,
                        new ScreenEnterContext(isHistoryReturn: false, restoredState: null),
                        cancellationToken
                    )
                );
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, operationName, route.GetType().Name, null);
                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Push, previousRoute, route);
                return entry;
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }
                else
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask ReplaceCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var registration = GetRegistration(route, allowResultRoute: false);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            var initialStackVersion = _stackVersion;
            var previousRoute = TopEntry?.Route;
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
                AddEntry(entry);
                committed = true;

                created.Screen.Bind(this, route, callControl: null);
                await InvokeLifecycleAsync(() =>
                    created.Screen.EnterInternalAsync(
                        route,
                        new ScreenEnterContext(isHistoryReturn: false, restoredState: null),
                        cancellationToken
                    )
                );
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, "Replace", route.GetType().Name, null);
                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Replace, previousRoute, route);
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }

                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask ResetCoreAsync(ScreenRoute route, CancellationToken cancellationToken)
        {
            var registration = GetRegistration(route, allowResultRoute: false);
            var created = await InvokeLifecycleAsync(() => registration.CreateAsync(cancellationToken));
            var committed = false;
            var initialStackVersion = _stackVersion;
            var previousRoute = TopEntry?.Route;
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
                AddEntry(entry);
                committed = true;

                created.Screen.Bind(this, route, callControl: null);
                await InvokeLifecycleAsync(() =>
                    created.Screen.EnterInternalAsync(
                        route,
                        new ScreenEnterContext(isHistoryReturn: false, restoredState: null),
                        cancellationToken
                    )
                );
                await ShowEntryAsync(entry, cancellationToken);
                await ActivateEntryAsync(entry, cancellationToken);
                _logTransitionCompleted(_logger, "Reset", route.GetType().Name, null);
                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Reset, previousRoute, route);
            }
            catch
            {
                if (!committed)
                {
                    created.Teardown();
                }

                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask<bool> PopCoreAsync(CancellationToken cancellationToken)
        {
            if (_entries.Count < MinimumEntriesForPop)
                return false;

            var initialStackVersion = _stackVersion;
            ScreenEntry? removed = null;
            try
            {
                removed = await RemoveTopCoreAsync(cancellationToken);
                await RevealTopAsync(cancellationToken);
                if (removed.Call is not null)
                {
                    DeliverCallAfterRemoval(removed.Call);
                }

                _logTransitionCompleted(_logger, "Pop", removed.Route.GetType().Name, null);
                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Back, removed.Route, TopEntry?.Route);
                return true;
            }
            catch
            {
                if (removed?.Call is not null)
                {
                    DeliverCallAfterRemoval(removed.Call);
                }

                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask<bool> PopToCoreAsync<TRoute>(CancellationToken cancellationToken)
            where TRoute : ScreenRoute
        {
            var targetIndex = -1;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].Route is TRoute)
                {
                    targetIndex = i;
                    break;
                }
            }

            if (targetIndex < 0)
                return false;

            if (targetIndex == _entries.Count - 1)
                return true;

            var initialStackVersion = _stackVersion;
            var outgoingRoute = TopEntry?.Route;
            try
            {
                while (_entries.Count - 1 > targetIndex)
                {
                    var removed = await RemoveTopCoreAsync(cancellationToken);
                    if (removed.Call is not null)
                    {
                        DeliverCallAfterRemoval(removed.Call);
                    }
                }

                await RevealTopAsync(cancellationToken);
                _logTransitionCompleted(_logger, "PopTo", typeof(TRoute).Name, null);
                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Back, outgoingRoute, TopEntry?.Route);
                return true;
            }
            catch
            {
                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask ClearAllCoreAsync(CancellationToken cancellationToken)
        {
            if (_entries.Count == 0)
                return;

            var initialStackVersion = _stackVersion;
            var outgoingRoute = TopEntry?.Route;
            List<Exception>? exceptions = null;
            try
            {
                while (_entries.Count > 0)
                {
                    var entry = _entries[^1];
                    try
                    {
                        var removed = await RemoveTopCoreAsync(cancellationToken);
                        if (removed.Call is not null)
                        {
                            DeliverCallAfterRemoval(removed.Call);
                        }
                    }
                    catch (Exception exception)
                    {
                        (exceptions ??= new List<Exception>()).Add(exception);
                        if (_entries.Count > 0 && ReferenceEquals(_entries[^1], entry))
                        {
                            RemoveEntryAt(_entries.Count - 1);
                            try
                            {
                                await ReleaseInstanceAsync(entry, cancellationToken);
                            }
                            catch (Exception releaseException)
                            {
                                exceptions.Add(releaseException);
                            }
                        }

                        if (entry.Call is not null)
                        {
                            DeliverCallAfterRemoval(entry.Call);
                        }
                    }
                }

                if (exceptions is not null)
                {
                    if (_stackVersion != initialStackVersion)
                    {
                        NotifyStackChangedIfMutatedSafe();
                    }

                    ThrowCapturedExceptions(exceptions);
                }

                NotifyStackChanged();
                NotifyTransitionCompleted(NavigationMode.Reset, outgoingRoute, null);
            }
            catch
            {
                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask ClearHistoryCoreAsync(CancellationToken cancellationToken)
        {
            var initialStackVersion = _stackVersion;
            List<Exception>? exceptions = null;
            try
            {
                while (_entries.Count >= MinimumEntriesForPop)
                {
                    var entry = _entries[0];
                    try
                    {
                        if (entry.IsShown)
                        {
                            await HideEntryAsync(entry, cancellationToken);
                        }

                        RemoveEntryAt(0);
                        await ReleaseInstanceAsync(entry, cancellationToken);
                        if (entry.Call is not null)
                        {
                            DeliverCallAfterRemoval(entry.Call);
                        }
                    }
                    catch (Exception exception)
                    {
                        (exceptions ??= new List<Exception>()).Add(exception);
                        if (_entries.Count > 0 && ReferenceEquals(_entries[0], entry))
                        {
                            RemoveEntryAt(0);
                            try
                            {
                                await ReleaseInstanceAsync(entry, cancellationToken);
                            }
                            catch (Exception releaseException)
                            {
                                exceptions.Add(releaseException);
                            }
                        }

                        if (entry.Call is not null)
                        {
                            DeliverCallAfterRemoval(entry.Call);
                        }
                    }
                }

                if (exceptions is not null)
                {
                    if (_stackVersion != initialStackVersion)
                    {
                        NotifyStackChangedIfMutatedSafe();
                    }

                    ThrowCapturedExceptions(exceptions);
                }

                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChanged();
                }
            }
            catch
            {
                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask<bool> HandleBackInputCoreAsync(CancellationToken cancellationToken)
        {
            var top = TopEntry;
            if (top is null)
                return false;

            var initialStackVersion = _stackVersion;
            try
            {
                if (top.Instance is { } instance)
                {
                    var result = await InvokeLifecycleAsync(() => instance.Screen.OnBackAsync(cancellationToken));
                    if (result == BackHandling.Handled || top.Call is { IsCompleted: true })
                        return true;
                }

                if (await PopCoreAsync(cancellationToken))
                    return true;

                if (top.Call is not null)
                {
                    var removed = await RemoveTopCoreAsync(cancellationToken);
                    DeliverCallAfterRemoval(removed.Call!);
                    _logTransitionCompleted(_logger, "Pop", removed.Route.GetType().Name, null);
                    NotifyStackChanged();
                    NotifyTransitionCompleted(NavigationMode.Back, removed.Route, null);
                    return true;
                }

                return false;
            }
            catch
            {
                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private async ValueTask<ScreenEntry> RemoveTopCoreAsync(CancellationToken cancellationToken)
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

            RemoveEntryAt(_entries.Count - 1);
            try
            {
                await ReleaseInstanceAsync(top, cancellationToken);
            }
            catch
            {
                if (top.Call is not null)
                {
                    DeliverCallAfterRemoval(top.Call);
                }

                throw;
            }

            return top;
        }

        private async ValueTask RevealTopAsync(CancellationToken cancellationToken)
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
                await InvokeLifecycleAsync(() =>
                    created.Screen.EnterInternalAsync(
                        top.Route,
                        new ScreenEnterContext(isHistoryReturn: true, restoredState),
                        cancellationToken
                    )
                );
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

        private async ValueTask ApplyCoverAsync(
            ScreenEntry entry,
            LowerScreenPolicy policy,
            CancellationToken cancellationToken
        )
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

        private async ValueTask ReleaseInstanceAsync(ScreenEntry entry, CancellationToken cancellationToken)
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

        private async ValueTask ActivateEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var instance = entry.Instance!;
            await InvokeLifecycleAsync(() => instance.Screen.OnActivateAsync(cancellationToken));
            entry.IsForeground = true;
        }

        private async ValueTask DeactivateEntryAsync(
            ScreenEntry entry,
            bool captureState,
            CancellationToken cancellationToken
        )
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

        private async ValueTask ShowEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
        {
            var presentation = entry.Instance?.Presentation;
            if (presentation is null)
                return;

            await InvokeLifecycleAsync(() => presentation.ShowAsync(cancellationToken));
            entry.IsShown = true;
        }

        private async ValueTask HideEntryAsync(ScreenEntry entry, CancellationToken cancellationToken)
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
                slot.CancelWait(slot.CallerCancellationToken);
            else
                slot.DeliverOutcome();
        }

        private void OnCallCancellationRequested(ScreenEntry entry, CallSlot slot, CancellationToken cancellationToken)
        {
            if (_disposed)
            {
                slot.CancelWait(cancellationToken);
                return;
            }

            if (!slot.TryMarkCallerCancellationRequested(cancellationToken))
                return;

            if (!_entries.Contains(entry) || !ReferenceEquals(TopEntry, entry))
            {
                slot.CancelWait(cancellationToken);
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

            if (_isTransitioning || _inLifecycleCallback)
            {
                _pendingCallCloses.Enqueue(new PendingCallClose(entry, slot));
                return;
            }

            _ = CloseCallAndObserveAsync(entry, slot);
        }

        private async Task CloseCallAndObserveAsync(ScreenEntry entry, CallSlot slot)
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

        private async ValueTask CloseCallCoreAsync(
            ScreenEntry entry,
            CallSlot slot,
            CancellationToken cancellationToken
        )
        {
            var initialStackVersion = _stackVersion;
            var removed = false;
            try
            {
                if (_entries.Contains(entry) && ReferenceEquals(TopEntry, entry))
                {
                    await RemoveTopCoreAsync(cancellationToken);
                    removed = true;
                    await RevealTopAsync(cancellationToken);
                }

                DeliverCallAfterRemoval(slot);
                _logCallClosed(_logger, entry.Route.GetType().Name, null);
                if (removed)
                {
                    NotifyStackChanged();
                    NotifyTransitionCompleted(NavigationMode.Back, entry.Route, TopEntry?.Route);
                }
            }
            catch
            {
                if (_stackVersion != initialStackVersion)
                {
                    NotifyStackChangedIfMutatedSafe();
                }

                throw;
            }
        }

        private readonly struct PendingCallClose
        {
            public PendingCallClose(ScreenEntry entry, CallSlot slot)
            {
                Entry = entry;
                Slot = slot;
            }

            public ScreenEntry Entry { get; }

            public CallSlot Slot { get; }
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
            private int _completed;

            public CallSlot(ScreenNavigator navigator) => _navigator = navigator;

            public TaskCompletionSource<object?> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Func<bool, object?, object?>? OutcomeFactory { get; set; }

            public bool CallerCancellationRequested { get; private set; }

            public CancellationToken CallerCancellationToken { get; private set; }

            public ScreenEntry Entry { get; set; } = null!;

            public bool IsCompleted => Volatile.Read(ref _completed) != 0;

            public bool HasValue { get; private set; }

            public object? Value { get; private set; }

            bool ICallControl.IsCompleted => IsCompleted;

            void ICallControl.Complete(object? result)
            {
                if (Interlocked.CompareExchange(ref _completed, 1, 0) != 0)
                    throw new InvalidOperationException("This screen call has already completed.");

                HasValue = true;
                Value = result;
                try
                {
                    _navigator.RequestCallClose(Entry, this);
                }
                catch
                {
                    HasValue = false;
                    Value = null;
                    Interlocked.Exchange(ref _completed, 0);
                    throw;
                }
            }

            void ICallControl.Dismiss()
            {
                if (Interlocked.CompareExchange(ref _completed, 1, 0) != 0)
                    throw new InvalidOperationException("This screen call has already completed.");

                HasValue = false;
                Value = null;
                try
                {
                    _navigator.RequestCallClose(Entry, this);
                }
                catch
                {
                    Interlocked.Exchange(ref _completed, 0);
                    throw;
                }
            }

            public bool TryMarkCallerCancellationRequested(CancellationToken cancellationToken)
            {
                if (Interlocked.CompareExchange(ref _completed, 1, 0) != 0)
                    return false;

                CallerCancellationRequested = true;
                CallerCancellationToken = cancellationToken;
                HasValue = false;
                Value = null;
                return true;
            }

            public void DeliverOutcome() =>
                Completion.TrySetResult(OutcomeFactory is not null ? OutcomeFactory(HasValue, Value) : Value);

            public void CancelWait(CancellationToken cancellationToken = default) =>
                Completion.TrySetCanceled(cancellationToken);

            public void TrySetException(Exception exception) => Completion.TrySetException(exception);
        }
    }
}
