#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace UnityKits.Input
{
    public interface IInputConfigService
    {
        void Load();

        void Save();

        UniTask<RebindResult> RebindAsync(InputAction action, int bindingIndex, CancellationToken cancellation = default);

        string GetDisplayString(InputAction action, int bindingIndex);

        InputBindingConflict? FindConflict(InputAction action, int bindingIndex);

        void ResetBinding(InputAction action, int bindingIndex);

        void ResetAll();
    }

    public sealed class InputConfigService : IInputConfigService
    {
        private const string CancelBindingPath = "<Keyboard>/escape";

        private static readonly Action<ILogger, Exception?> _loadAppliedMessage = LoggerMessage.Define(LogLevel.Debug, new EventId(1, "LoadApplied"), "保存済みのバインディング上書きを適用しました");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindCompletedMessage = LoggerMessage.Define<string, int, string>(LogLevel.Information, new EventId(2, "RebindCompleted"), "バインディングを変更しました: {Action} [{BindingIndex}] -> {NewPath}");
        private static readonly Action<ILogger, string, int, Exception?> _rebindCanceledMessage = LoggerMessage.Define<string, int>(LogLevel.Debug, new EventId(3, "RebindCanceled"), "リバインドがキャンセルされました: {Action} [{BindingIndex}]");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindConflictMessage = LoggerMessage.Define<string, int, string>(LogLevel.Warning, new EventId(4, "RebindConflict"), "バインディングの競合のため付け替えを取り消しました: {Action} [{BindingIndex}] は {Path} と競合します");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindDeviceMismatchMessage = LoggerMessage.Define<string, int, string>(LogLevel.Warning, new EventId(5, "RebindDeviceMismatch"), "デバイスがコントロールスキームに合わないため付け替えを取り消しました: {Action} [{BindingIndex}] への {Path}");

        private readonly InputActionAsset _asset;
        private readonly IInputBindingStore _store;
        private readonly ILogger<InputConfigService> _logger;
        private InputActionRebindingExtensions.RebindingOperation? _currentOperation;
        private IDisposable? _pressSubscription;

        public InputConfigService(InputActionAsset asset, IInputBindingStore store, ILogger<InputConfigService>? logger = null)
        {
            if (asset == null)
                throw new ArgumentNullException(nameof(asset));
            if (store is null)
                throw new ArgumentNullException(nameof(store));

            _asset = asset;
            _store = store;
            _logger = logger ?? NullLogger<InputConfigService>.Instance;
        }

        public void Load()
        {
            var json = _store.Load();
            if (string.IsNullOrEmpty(json))
                return;

            _asset.LoadBindingOverridesFromJson(json);
            _loadAppliedMessage(_logger, null);
        }

        public void Save()
        {
            _store.Save(_asset.SaveBindingOverridesAsJson());
        }

        public UniTask<RebindResult> RebindAsync(InputAction action, int bindingIndex, CancellationToken cancellation = default)
        {
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            ValidateBindingIndex(action, bindingIndex);

            if (action.bindings[bindingIndex].isComposite)
            {
                throw new ArgumentException("コンポジット自体は付け替えできません。構成要素のバインディングを指定してください。", nameof(bindingIndex));
            }

            if (_currentOperation != null)
            {
                throw new InvalidOperationException("リバインドが既に実行中です。");
            }

            return RebindCoreAsync(action, bindingIndex, cancellation);
        }

        public string GetDisplayString(InputAction action, int bindingIndex)
        {
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            ValidateBindingIndex(action, bindingIndex);

            return action.GetBindingDisplayString(bindingIndex, InputBinding.DisplayStringOptions.DontUseShortDisplayNames);
        }

        public InputBindingConflict? FindConflict(InputAction action, int bindingIndex)
        {
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            ValidateBindingIndex(action, bindingIndex);

            return InputBindingRules.FindConflict(_asset, action, bindingIndex);
        }

        public void ResetBinding(InputAction action, int bindingIndex)
        {
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            ValidateBindingIndex(action, bindingIndex);

            action.RemoveBindingOverride(bindingIndex);
            Save();
        }

        public void ResetAll()
        {
            _asset.RemoveAllBindingOverrides();
            _store.Clear();
        }

        private async UniTask<RebindResult> RebindCoreAsync(InputAction action, int bindingIndex, CancellationToken cancellation)
        {
            var targetBinding = action.bindings[bindingIndex];
            var previousOverridePath = targetBinding.overridePath;
            var previousEffectivePath = targetBinding.effectivePath;

            var completion = new UniTaskCompletionSource<RebindResult>();
            string? mismatchPath = null;

            action.Disable();

            var operation = action
                .PerformInteractiveRebinding(bindingIndex)
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithCancelingThrough(CancelBindingPath)
                .OnCancel(op =>
                {
                    CompleteOperation(op, action);

                    var mismatch = mismatchPath;
                    if (mismatch != null)
                    {
                        _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, mismatch, null);
                        completion.TrySetResult(RebindResult.DeviceMismatch(mismatch));
                        return;
                    }

                    _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                    completion.TrySetResult(RebindResult.Canceled);
                })
                .OnComplete(op =>
                {
                    var newPath = action.bindings[bindingIndex].effectivePath;
                    CompleteOperation(op, action);

                    if (string.IsNullOrEmpty(newPath))
                    {
                        RestoreOverride(action, bindingIndex, previousOverridePath);
                        _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                        completion.TrySetResult(RebindResult.Canceled);
                        return;
                    }

                    // 同じ入力への付け替えは変更なしとして扱う（既存の重なりを競合と誤判定しないため）
                    if (string.Equals(newPath, previousEffectivePath, StringComparison.OrdinalIgnoreCase))
                    {
                        Save();
                        _rebindCompletedMessage(_logger, action.name, bindingIndex, newPath, null);
                        completion.TrySetResult(RebindResult.Completed(newPath));
                        return;
                    }

                    if (!InputBindingRules.IsDeviceAllowed(_asset, targetBinding, newPath))
                    {
                        RestoreOverride(action, bindingIndex, previousOverridePath);
                        _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, newPath, null);
                        completion.TrySetResult(RebindResult.DeviceMismatch(newPath));
                        return;
                    }

                    var conflict = InputBindingRules.FindConflict(_asset, action, bindingIndex);
                    if (conflict != null)
                    {
                        RestoreOverride(action, bindingIndex, previousOverridePath);
                        _rebindConflictMessage(_logger, action.name, bindingIndex, conflict.Value.Path, null);
                        completion.TrySetResult(RebindResult.Conflicted(conflict.Value));
                        return;
                    }

                    Save();
                    _rebindCompletedMessage(_logger, action.name, bindingIndex, newPath, null);
                    completion.TrySetResult(RebindResult.Completed(newPath));
                });

            _currentOperation = operation;

            _pressSubscription = InputSystem.onAnyButtonPress.Call(control =>
            {
                // キャンセル操作はスキームによらず操作側が取り消すため、不一致には分類しない
                if (InputControlPath.Matches(CancelBindingPath, control))
                    return;
                if (InputBindingRules.IsControlAllowed(_asset, targetBinding, control))
                    return;

                mismatchPath = InputBindingRules.ToBindingPath(control);
                operation.Cancel();
            });

            if (cancellation.IsCancellationRequested)
            {
                CompleteOperation(operation, action);
                return RebindResult.Canceled;
            }

            using var registration = cancellation.Register(() => operation.Cancel());
            operation.Start();

            return await completion.Task;
        }

        private void CompleteOperation(InputActionRebindingExtensions.RebindingOperation operation, InputAction action)
        {
            if (ReferenceEquals(_currentOperation, operation))
                _currentOperation = null;

            _pressSubscription?.Dispose();
            _pressSubscription = null;

            operation.Dispose();
            action.Enable();
        }

        private static void RestoreOverride(InputAction action, int bindingIndex, string? previousOverridePath)
        {
            if (previousOverridePath == null)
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
            {
                throw new ArgumentOutOfRangeException(nameof(bindingIndex), bindingIndex, "バインディングの範囲外です。");
            }
        }
    }
}
