#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public interface IInputConfigService
    {
        /// <summary>保存済みのバインディング上書きを読み込んでアセットへ適用する。起動時に、入力を有効化する前に1回呼ぶ想定</summary>
        void Load();

        /// <summary>現在のバインディング上書きを保存する</summary>
        void Save();

        /// <summary>
        /// 対象バインディングへの次の入力を待ち受けて付け替える、対話的リバインド。
        /// 実行中は対象アクションだけを無効化し、終わったら有効化する。
        /// マウスの移動・位置・スクロールは付け替え対象にせず、ESC（キーボード）または呼び出し側のトークンでキャンセルできる。
        /// 対象バインディングのコントロールスキームで使えないデバイスの入力や、他のバインディングと競合する入力は適用せず、元のバインディングに戻して結果で知らせる。
        /// 成功した場合は自動で保存する。リバインドが既に実行中の場合は <see cref="InvalidOperationException"/> を投げる。
        /// </summary>
        UniTask<RebindResult> RebindAsync(InputAction action, int bindingIndex, CancellationToken cancellation = default);

        /// <summary>バインディングの表示用文字列（例: "Space"）を返す。設定画面のキー表示に使う想定</summary>
        string GetDisplayString(InputAction action, int bindingIndex);

        /// <summary>
        /// 対象バインディングの現在の実効パスが他のバインディングと競合していれば、その競合先を返す。競合がなければ null。
        /// </summary>
        InputBindingConflict? FindConflict(InputAction action, int bindingIndex);

        /// <summary>対象バインディングの上書きを消して既定に戻し、保存する</summary>
        void ResetBinding(InputAction action, int bindingIndex);

        /// <summary>すべてのバインディングの上書きを消して既定に戻し、保存済みの上書きも消す</summary>
        void ResetAll();
    }

    /// <summary>
    /// 入力コンフィグ（キーバインド変更）のサービス。
    /// ホストの入力サービスが使うのと同じ InputActionAsset に対してバインディング上書きを適用するので、
    /// ここでの変更はそのままゲーム中の入力へ反映される。スナップショット方式の読み取りには関与しない。
    /// </summary>
    public sealed class InputConfigService : IInputConfigService
    {
        private static readonly Action<ILogger, Exception?> _loadAppliedMessage = LoggerMessage.Define(LogLevel.Debug, new EventId(1, "LoadApplied"), "保存済みのバインディング上書きを適用しました");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindCompletedMessage = LoggerMessage.Define<string, int, string>(LogLevel.Information, new EventId(2, "RebindCompleted"), "バインディングを変更しました: {Action} [{BindingIndex}] -> {NewPath}");
        private static readonly Action<ILogger, string, int, Exception?> _rebindCanceledMessage = LoggerMessage.Define<string, int>(LogLevel.Debug, new EventId(3, "RebindCanceled"), "リバインドがキャンセルされました: {Action} [{BindingIndex}]");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindConflictMessage = LoggerMessage.Define<string, int, string>(LogLevel.Warning, new EventId(4, "RebindConflict"), "バインディングの競合のため付け替えを取り消しました: {Action} [{BindingIndex}] は {Path} と競合します");
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindDeviceMismatchMessage = LoggerMessage.Define<string, int, string>(LogLevel.Warning, new EventId(5, "RebindDeviceMismatch"), "デバイスがコントロールスキームに合わないため付け替えを取り消しました: {Action} [{BindingIndex}] への {Path}");

        private readonly InputActionAsset _asset;
        private readonly IInputBindingStore _store;
        private readonly ILogger<InputConfigService> _logger;
        private InputActionRebindingExtensions.RebindingOperation? _currentOperation;

        /// <summary>
        /// 保存先はホストが <see cref="IInputBindingStore"/> の実装で渡す。
        /// ロガーを渡さなければログは出力されない。
        /// </summary>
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

            action.Disable();

            var operation = action
                .PerformInteractiveRebinding(bindingIndex)
                // マウスの移動・位置・スクロールは「入力」として拾わない
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnCancel(op =>
                {
                    CompleteOperation(op, action);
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
