using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace UnityKits.Input
{
    public sealed class InputBindings
    {
        private static readonly Action<ILogger, Exception?> _loadAppliedMessage = LoggerMessage.Define(
            LogLevel.Debug,
            new EventId(1, "LoadApplied"),
            "保存済みのバインディング上書きを適用しました"
        );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindCompletedMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Information,
                new EventId(2, "RebindCompleted"),
                "バインディングを変更しました: {Action} [{BindingIndex}] -> {NewPath}"
            );
        private static readonly Action<ILogger, string, int, Exception?> _rebindCanceledMessage = LoggerMessage.Define<
            string,
            int
        >(
            LogLevel.Debug,
            new EventId(3, "RebindCanceled"),
            "リバインドがキャンセルされました: {Action} [{BindingIndex}]"
        );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindConflictMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Warning,
                new EventId(4, "RebindConflict"),
                "バインディングの競合のため付け替えを取り消しました: {Action} [{BindingIndex}] は {Path} と競合します"
            );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindDeviceMismatchMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Warning,
                new EventId(5, "RebindDeviceMismatch"),
                "デバイスがコントロールスキームに合わないため付け替えを取り消しました: {Action} [{BindingIndex}] への {Path}"
            );
        private static readonly Action<ILogger, Exception?> _loadFailedMessage = LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(6, "LoadFailed"),
            "保存済みのバインディング上書きの読み込みに失敗したため既定バインディングを維持します"
        );

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly IInputBindingStore _store;
        private readonly ILogger<InputService> _logger;
        private InputActionRebindingExtensions.RebindingOperation? _currentOperation;
        private IDisposable? _pressSubscription;
        private Action? _disposeActiveOperation;
        private bool _isRebinding;

        internal InputBindings(
            InputService service,
            InputActionAsset asset,
            IInputBindingStore store,
            ILogger<InputService> logger
        )
        {
            _service = service;
            _asset = asset;
            _store = store;
            _logger = logger;
        }

        internal InputService Service => _service;

        public bool IsRebinding => _isRebinding;

        public event Action? Changed;

        public event Action<bool>? IsRebindingChanged;

        public void Load()
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();

            var json = _store.LoadOverridesJson();
            if (string.IsNullOrWhiteSpace(json))
                return;

            try
            {
                _asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception ex)
            {
                _loadFailedMessage(_logger, ex);
                return;
            }

            _loadAppliedMessage(_logger, null);
            Changed?.Invoke();
        }

        public void Save()
        {
            _service.ThrowIfDisposed();

            _store.SaveOverridesJson(_asset.SaveBindingOverridesAsJson());
        }

        public RebindBuilder Rebind(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);

            return new RebindBuilder(this, action, bindingIndex, RebindOptions.Default);
        }

        public ValueTask<RebindResult> RebindAsync(
            InputAction action,
            int bindingIndex,
            CancellationToken cancellationToken = default
        )
        {
            return RebindAsync(action, bindingIndex, RebindOptions.Default, cancellationToken);
        }

        public ValueTask<RebindResult> RebindAsync(
            InputAction action,
            int bindingIndex,
            RebindOptions options,
            CancellationToken cancellationToken = default
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);

            if (_isRebinding)
                throw new InvalidOperationException("リバインドが既に実行中です。");

            if (cancellationToken.IsCancellationRequested)
                return new ValueTask<RebindResult>(Task.FromCanceled<RebindResult>(cancellationToken));

            return RebindCoreAsync(action, bindingIndex, options, cancellationToken);
        }

        public InputBindingConflict? FindConflict(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);

            return InputBindingRules.FindConflict(_asset, action, bindingIndex);
        }

        public void Reset(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);

            var previousOverridePath = action.bindings[bindingIndex].overridePath;
            action.RemoveBindingOverride(bindingIndex);
            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null)
                    RestoreOverride(action, bindingIndex, previousOverridePath);
                throw;
            }

            Changed?.Invoke();
        }

        public void ResetAll()
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();

            var previousJson = _asset.SaveBindingOverridesAsJson();
            _asset.RemoveAllBindingOverrides();
            try
            {
                _store.Clear();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null && !string.IsNullOrWhiteSpace(previousJson))
                    _asset.LoadBindingOverridesFromJson(previousJson);

                throw;
            }

            Changed?.Invoke();
        }

        internal void DisposeInternal()
        {
            _disposeActiveOperation?.Invoke();
            _pressSubscription?.Dispose();
            _pressSubscription = null;
            _currentOperation?.Dispose();
            _currentOperation = null;
            _disposeActiveOperation = null;
            _isRebinding = false;
            Changed = null;
            IsRebindingChanged = null;
        }

        private async ValueTask<RebindResult> RebindCoreAsync(
            InputAction action,
            int bindingIndex,
            RebindOptions options,
            CancellationToken cancellationToken
        )
        {
            _isRebinding = true;
            var notifiedRebinding = false;

            try
            {
                var targetBinding = action.bindings[bindingIndex];
                var previousOverridePath = targetBinding.overridePath;
                var previousEffectivePath = targetBinding.effectivePath;
                var wasMapInActiveMaps = IsMapInActiveMaps(action.actionMap);

                IDisposable? suppressScope = null;
                var wasActionEnabled = false;
                if (options.SuppressInput)
                {
                    suppressScope = _service.Suppress();
                    // InputService 管理外で直接有効化されたアクションが渡された場合もリバインド開始が失敗しないよう一時無効化する
                    if (action.enabled)
                    {
                        wasActionEnabled = true;
                        action.Disable();
                    }
                }
                else
                {
                    wasActionEnabled = action.enabled;
                    action.Disable();
                }

                var completion = new TaskCompletionSource<RebindResult>();
                var syncContext = SynchronizationContext.Current;
                var mainThreadId = Environment.CurrentManagedThreadId;
                string? mismatchPath = null;
                var canceledByToken = 0;
                var canceledByDispose = 0;
                var finished = 0;

                InputActionRebindingExtensions.RebindingOperation? operation = null;
                try
                {
                    operation = action.PerformInteractiveRebinding(bindingIndex);

                    var excludedControls = options.ExcludedControls;
                    if (excludedControls is not null)
                    {
                        for (var i = 0; i < excludedControls.Count; i++)
                        {
                            var excludedControl = excludedControls[i];
                            if (!string.IsNullOrWhiteSpace(excludedControl))
                                operation.WithControlsExcluding(excludedControl);
                        }
                    }

                    var cancelControlPath = string.IsNullOrWhiteSpace(options.CancelControlPath)
                        ? null
                        : options.CancelControlPath;

                    // PerformInteractiveRebinding が非 Button アクションへ Escape を自動設定するため、null 時に呼び出しを省略しない
                    operation.WithCancelingThrough(cancelControlPath ?? string.Empty);

                    options.ConfigureOperation?.Invoke(operation);

                    operation
                        .OnCancel(op =>
                        {
                            if (Interlocked.Exchange(ref finished, 1) != 0)
                                return;

                            try
                            {
                                CleanupOperationResources(
                                    op,
                                    action,
                                    suppressScope,
                                    wasActionEnabled,
                                    wasMapInActiveMaps
                                );

                                if (Volatile.Read(ref canceledByToken) != 0)
                                {
                                    completion.TrySetCanceled(cancellationToken);
                                    return;
                                }

                                if (Volatile.Read(ref canceledByDispose) != 0)
                                {
                                    completion.TrySetCanceled();
                                    return;
                                }

                                var mismatch = mismatchPath;
                                if (mismatch is not null)
                                {
                                    _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, mismatch, null);
                                    completion.TrySetResult(new RebindResult.DeviceMismatch(mismatch));
                                    return;
                                }

                                _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                                completion.TrySetResult(RebindResult.Canceled.Instance);
                            }
                            catch (Exception ex)
                            {
                                if (ReferenceEquals(_currentOperation, op))
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );

                                completion.TrySetException(ex);
                            }
                        })
                        .OnComplete(op =>
                        {
                            if (Interlocked.Exchange(ref finished, 1) != 0)
                                return;

                            try
                            {
                                var newPath = action.bindings[bindingIndex].effectivePath;

                                if (string.IsNullOrEmpty(newPath))
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                                    completion.TrySetResult(RebindResult.Canceled.Instance);
                                    return;
                                }

                                // 既存の重なりを競合と誤判定しないため、同じ入力への付け替えは競合検査へ進めない
                                if (string.Equals(newPath, previousEffectivePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    completion.TrySetResult(new RebindResult.Completed(newPath));
                                    return;
                                }

                                var selectedControl = op.selectedControl;
                                var isAllowed = selectedControl is not null
                                    ? InputBindingRules.IsControlAllowed(_asset, targetBinding, selectedControl)
                                    : InputBindingRules.IsDeviceAllowed(_asset, targetBinding, newPath);
                                if (!isAllowed)
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, newPath, null);
                                    completion.TrySetResult(new RebindResult.DeviceMismatch(newPath));
                                    return;
                                }

                                var conflict = InputBindingRules.FindConflict(_asset, action, bindingIndex);
                                if (conflict is not null)
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    _rebindConflictMessage(
                                        _logger,
                                        action.name,
                                        bindingIndex,
                                        conflict.Value.Path,
                                        null
                                    );
                                    completion.TrySetResult(new RebindResult.Conflicted(conflict.Value));
                                    return;
                                }

                                CleanupOperationResources(
                                    op,
                                    action,
                                    suppressScope,
                                    wasActionEnabled,
                                    wasMapInActiveMaps
                                );
                                completion.TrySetResult(new RebindResult.Completed(newPath));
                            }
                            catch (Exception ex)
                            {
                                if (!_service.IsDisposed)
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                if (ReferenceEquals(_currentOperation, op))
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );

                                completion.TrySetException(ex);
                            }
                        });

                    _currentOperation = operation;
                    notifiedRebinding = true;
                    IsRebindingChanged?.Invoke(true);
                    _disposeActiveOperation = () =>
                    {
                        if (Volatile.Read(ref finished) != 0)
                            return;

                        Interlocked.Exchange(ref canceledByDispose, 1);
                        operation.Cancel();
                    };

                    _pressSubscription = InputSystem.onAnyButtonPress.Call(control =>
                    {
                        // キャンセル操作はスキームによらず操作側が取り消すため、不一致には分類しない
                        if (cancelControlPath is not null && InputControlPath.Matches(cancelControlPath, control))
                            return;
                        if (IsExcludedControl(excludedControls, control))
                            return;
                        if (InputBindingRules.IsControlAllowed(_asset, targetBinding, control))
                            return;

                        mismatchPath = InputBindingRules.ToBindingPath(control);
                        operation.Cancel();
                    });

                    operation.Start();
                }
                catch
                {
                    if (Interlocked.Exchange(ref finished, 1) == 0)
                        CleanupOperationResources(
                            operation,
                            action,
                            suppressScope,
                            wasActionEnabled,
                            wasMapInActiveMaps
                        );

                    throw;
                }

                void CancelFromToken()
                {
                    if (Volatile.Read(ref finished) != 0)
                        return;

                    Interlocked.Exchange(ref canceledByToken, 1);
                    operation.Cancel();
                }

                RebindResult result;
                using (
                    cancellationToken.Register(() =>
                    {
                        if (Volatile.Read(ref finished) != 0)
                            return;

                        if (syncContext is not null && Environment.CurrentManagedThreadId != mainThreadId)
                        {
                            syncContext.Post(_ => CancelFromToken(), null);
                        }
                        else
                        {
                            CancelFromToken();
                        }
                    })
                )
                {
                    result = await completion.Task;
                }

                // InputSystem の onEvent / onAfterUpdate コールバック内で呼び出し元を同期再開すると、
                // RebindingOperation の後処理完了前かつ InputManager.OnUpdate 実行中に後続のリバインドや
                // イベント投入が走り再入不整合を起こすため、次フレームの Update へ抜けてから結果を返す。
                await UnityEngine.Awaitable.NextFrameAsync(CancellationToken.None);

                if (_service.IsDisposed)
                {
                    if (_asset != null)
                        RestoreOverride(action, bindingIndex, previousOverridePath);

                    throw new OperationCanceledException();
                }

                if (result is RebindResult.Completed completed)
                {
                    try
                    {
                        Save();
                    }
                    catch
                    {
                        if (!_service.IsDisposed && _asset != null)
                            RestoreOverride(action, bindingIndex, previousOverridePath);

                        throw;
                    }

                    _isRebinding = false;
                    if (notifiedRebinding)
                    {
                        notifiedRebinding = false;
                        if (!_service.IsDisposed)
                            IsRebindingChanged?.Invoke(false);
                    }

                    _rebindCompletedMessage(_logger, action.name, bindingIndex, completed.Path, null);
                    Changed?.Invoke();
                }

                return result;
            }
            finally
            {
                _isRebinding = false;
                if (notifiedRebinding && !_service.IsDisposed)
                    IsRebindingChanged?.Invoke(false);
            }
        }

        private void CleanupOperationResources(
            InputActionRebindingExtensions.RebindingOperation? operation,
            InputAction action,
            IDisposable? suppressScope,
            bool wasActionEnabled,
            bool wasMapInActiveMaps
        )
        {
            if (operation is not null && ReferenceEquals(_currentOperation, operation))
            {
                _currentOperation = null;
                _disposeActiveOperation = null;
            }

            _pressSubscription?.Dispose();
            _pressSubscription = null;

            operation?.Dispose();
            suppressScope?.Dispose();

            if (wasActionEnabled && ShouldReenableAction(action, wasMapInActiveMaps))
                action.Enable();
        }

        private bool ShouldReenableAction(InputAction action, bool wasMapInActiveMaps)
        {
            if (_service.IsDisposed)
                return false;

            if (!wasMapInActiveMaps)
                return true;

            return !_service.IsSuppressed && IsMapInActiveMaps(action.actionMap);
        }

        private bool IsMapInActiveMaps(InputActionMap? actionMap)
        {
            if (actionMap is null)
                return false;

            var activeMaps = _service.ActiveMaps;
            for (var i = 0; i < activeMaps.Count; i++)
            {
                if (ReferenceEquals(activeMaps[i], actionMap))
                    return true;
            }

            return false;
        }

        private void ThrowIfRebinding()
        {
            if (_isRebinding)
                throw new InvalidOperationException("リバインドの実行中は操作できません。");
        }

        private void ValidateAction(InputAction action)
        {
            if (!ReferenceEquals(action.actionMap?.asset, _asset))
                throw new ArgumentException(
                    "指定されたアクションはこのサービスのアセットに属していません。",
                    nameof(action)
                );
        }

        private static bool IsExcludedControl(IReadOnlyList<string>? excludedControls, InputControl control)
        {
            if (excludedControls is null)
                return false;

            for (var i = 0; i < excludedControls.Count; i++)
            {
                var excluded = excludedControls[i];
                if (!string.IsNullOrWhiteSpace(excluded) && InputControlPath.Matches(excluded, control))
                    return true;
            }

            return false;
        }

        private static void RestoreOverride(InputAction action, int bindingIndex, string? previousOverridePath)
        {
            if (previousOverridePath is null)
            {
                action.RemoveBindingOverride(bindingIndex);
            }
            else
            {
                action.ApplyBindingOverride(bindingIndex, previousOverridePath);
            }
        }

        private static void ValidateBindingIndex(InputAction action, int bindingIndex)
        {
            if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
                throw new ArgumentOutOfRangeException(
                    nameof(bindingIndex),
                    bindingIndex,
                    "バインディングの範囲外です。"
                );
        }

        private static void ValidateRebindableBinding(InputAction action, int bindingIndex)
        {
            if (action.bindings[bindingIndex].isComposite)
                throw new ArgumentException(
                    "コンポジット自体は付け替えできません。構成要素のバインディングを指定してください。",
                    nameof(bindingIndex)
                );
        }
    }
}
