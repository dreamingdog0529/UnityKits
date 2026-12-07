using System;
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

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly IInputBindingStore _store;
        private readonly ILogger<InputService> _logger;
        private InputActionRebindingExtensions.RebindingOperation? _currentOperation;
        private IDisposable? _pressSubscription;
        private Action? _disposeActiveOperation;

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

        public bool IsRebinding => _currentOperation is not null;

        public event Action? Changed;

        public event Action<bool>? IsRebindingChanged;

        public InputBindings Load()
        {
            _service.ThrowIfDisposed();

            var json = _store.LoadOverridesJson();
            if (string.IsNullOrEmpty(json))
                return this;

            _asset.LoadBindingOverridesFromJson(json);
            _loadAppliedMessage(_logger, null);
            Changed?.Invoke();
            return this;
        }

        public InputBindings Save()
        {
            _service.ThrowIfDisposed();

            _store.SaveOverridesJson(_asset.SaveBindingOverridesAsJson());
            return this;
        }

        public RebindBuilder Rebind(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);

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

            if (action.bindings[bindingIndex].isComposite)
                throw new ArgumentException(
                    "コンポジット自体は付け替えできません。構成要素のバインディングを指定してください。",
                    nameof(bindingIndex)
                );

            if (_currentOperation is not null)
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

        public InputBindings Reset(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);

            action.RemoveBindingOverride(bindingIndex);
            Save();
            Changed?.Invoke();
            return this;
        }

        public InputBindings ResetAll()
        {
            _service.ThrowIfDisposed();

            _asset.RemoveAllBindingOverrides();
            _store.Clear();
            Changed?.Invoke();
            return this;
        }

        internal void DisposeInternal()
        {
            _disposeActiveOperation?.Invoke();
            _pressSubscription?.Dispose();
            _pressSubscription = null;
            _currentOperation?.Dispose();
            _currentOperation = null;
            _disposeActiveOperation = null;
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
            var targetBinding = action.bindings[bindingIndex];
            var previousOverridePath = targetBinding.overridePath;
            var previousEffectivePath = targetBinding.effectivePath;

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
            string? mismatchPath = null;
            var canceledByToken = false;
            var canceledByDispose = false;
            var finished = false;

            InputActionRebindingExtensions.RebindingOperation? operation = null;
            try
            {
                operation = action.PerformInteractiveRebinding(bindingIndex);

                if (options.ExcludedControls is not null)
                {
                    foreach (var excludedControl in options.ExcludedControls)
                    {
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
                        finished = true;
                        CompleteOperation(op, action, suppressScope, wasActionEnabled);

                        if (canceledByToken)
                        {
                            completion.TrySetCanceled(cancellationToken);
                            return;
                        }

                        if (canceledByDispose)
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
                        completion.TrySetResult(new RebindResult.Canceled());
                    })
                    .OnComplete(op =>
                    {
                        finished = true;
                        var newPath = action.bindings[bindingIndex].effectivePath;

                        if (string.IsNullOrEmpty(newPath))
                        {
                            RestoreOverride(action, bindingIndex, previousOverridePath);
                            CompleteOperation(op, action, suppressScope, wasActionEnabled);
                            _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                            completion.TrySetResult(new RebindResult.Canceled());
                            return;
                        }

                        // 既存の重なりを競合と誤判定しないため、同じ入力への付け替えは競合検査へ進めない
                        if (string.Equals(newPath, previousEffectivePath, StringComparison.OrdinalIgnoreCase))
                        {
                            CompleteOperation(op, action, suppressScope, wasActionEnabled);
                            Save();
                            Changed?.Invoke();
                            _rebindCompletedMessage(_logger, action.name, bindingIndex, newPath, null);
                            completion.TrySetResult(new RebindResult.Completed(newPath));
                            return;
                        }

                        if (!InputBindingRules.IsDeviceAllowed(_asset, targetBinding, newPath))
                        {
                            RestoreOverride(action, bindingIndex, previousOverridePath);
                            CompleteOperation(op, action, suppressScope, wasActionEnabled);
                            _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, newPath, null);
                            completion.TrySetResult(new RebindResult.DeviceMismatch(newPath));
                            return;
                        }

                        var conflict = InputBindingRules.FindConflict(_asset, action, bindingIndex);
                        if (conflict is not null)
                        {
                            RestoreOverride(action, bindingIndex, previousOverridePath);
                            CompleteOperation(op, action, suppressScope, wasActionEnabled);
                            _rebindConflictMessage(_logger, action.name, bindingIndex, conflict.Value.Path, null);
                            completion.TrySetResult(new RebindResult.Conflicted(conflict.Value));
                            return;
                        }

                        CompleteOperation(op, action, suppressScope, wasActionEnabled);
                        Save();
                        Changed?.Invoke();
                        _rebindCompletedMessage(_logger, action.name, bindingIndex, newPath, null);
                        completion.TrySetResult(new RebindResult.Completed(newPath));
                    });

                _currentOperation = operation;
                IsRebindingChanged?.Invoke(true);
                _disposeActiveOperation = () =>
                {
                    if (finished)
                        return;

                    canceledByDispose = true;
                    operation.Cancel();
                };

                _pressSubscription = InputSystem.onAnyButtonPress.Call(control =>
                {
                    // キャンセル操作はスキームによらず操作側が取り消すため、不一致には分類しない
                    if (cancelControlPath is not null && InputControlPath.Matches(cancelControlPath, control))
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
                if (!finished)
                {
                    finished = true;
                    CompleteOperation(operation, action, suppressScope, wasActionEnabled);
                }

                throw;
            }

            RebindResult result;
            using (
                cancellationToken.Register(() =>
                {
                    if (finished)
                        return;

                    canceledByToken = true;
                    operation.Cancel();
                })
            )
            {
                result = await completion.Task;
            }

            // InputSystem の onEvent / onAfterUpdate コールバック内で呼び出し元を同期再開すると、
            // RebindingOperation の後処理完了前かつ InputManager.OnUpdate 実行中に後続のリバインドや
            // イベント投入が走り再入不整合を起こすため、次フレームの Update へ抜けてから結果を返す。
            await UnityEngine.Awaitable.NextFrameAsync(CancellationToken.None);
            return result;
        }

        private void CompleteOperation(
            InputActionRebindingExtensions.RebindingOperation? operation,
            InputAction action,
            IDisposable? suppressScope,
            bool wasActionEnabled
        )
        {
            var wasRebinding = false;
            if (operation is not null && ReferenceEquals(_currentOperation, operation))
            {
                _currentOperation = null;
                _disposeActiveOperation = null;
                wasRebinding = true;
            }

            _pressSubscription?.Dispose();
            _pressSubscription = null;

            operation?.Dispose();
            suppressScope?.Dispose();

            if (wasActionEnabled && !_service.IsDisposed)
                action.Enable();

            if (wasRebinding && !_service.IsDisposed)
                IsRebindingChanged?.Invoke(false);
        }

        private void ValidateAction(InputAction action)
        {
            if (!ReferenceEquals(action.actionMap?.asset, _asset))
                throw new ArgumentException(
                    "指定されたアクションはこのサービスのアセットに属していません。",
                    nameof(action)
                );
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
    }
}
