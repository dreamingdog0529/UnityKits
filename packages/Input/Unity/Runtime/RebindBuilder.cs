using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public readonly struct RebindBuilder
    {
        private readonly InputBindings? _bindings;
        private readonly InputAction? _action;
        private readonly int _bindingIndex;
        private readonly RebindOptions? _options;

        internal RebindBuilder(InputBindings bindings, InputAction action, int bindingIndex, RebindOptions options)
        {
            _bindings = bindings;
            _action = action;
            _bindingIndex = bindingIndex;
            _options = options;
        }

        public RebindBuilder CancelWith(string? controlPath)
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.WithCancelControl(controlPath));
        }

        public RebindBuilder WithoutCancel()
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.WithoutCancelControl());
        }

        public RebindBuilder Exclude(string controlPath)
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.WithExcludedControl(controlPath));
        }

        public RebindBuilder WithExcludedControls(IReadOnlyList<string> excludedControls)
        {
            EnsureValid();
            return new RebindBuilder(
                _bindings!,
                _action!,
                _bindingIndex,
                _options!.WithExcludedControls(excludedControls)
            );
        }

        public RebindBuilder SuppressInput(bool suppress = true)
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.WithSuppressInput(suppress));
        }

        public RebindBuilder WithConflictScope(RebindConflictScope conflictScope)
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.WithConflictScope(conflictScope));
        }

        public RebindBuilder WithConflictResolution(RebindConflictResolution conflictResolution)
        {
            EnsureValid();
            return new RebindBuilder(
                _bindings!,
                _action!,
                _bindingIndex,
                _options!.WithConflictResolution(conflictResolution)
            );
        }

        public RebindBuilder AllowScrollWheelDirections()
        {
            EnsureValid();
            return new RebindBuilder(_bindings!, _action!, _bindingIndex, _options!.AllowScrollWheelDirections());
        }

        public RebindBuilder Configure(Action<InputActionRebindingExtensions.RebindingOperation>? configureOperation)
        {
            EnsureValid();
            return new RebindBuilder(
                _bindings!,
                _action!,
                _bindingIndex,
                _options!.WithConfigureOperation(configureOperation)
            );
        }

        public ValueTask<RebindResult> StartAsync(CancellationToken cancellationToken = default)
        {
            EnsureValid();
            return _bindings!.RebindAsync(_action!, _bindingIndex, _options!, cancellationToken);
        }

        private void EnsureValid()
        {
            if (_bindings is null || _action is null || _options is null)
                throw new InvalidOperationException("未初期化の RebindBuilder は使用できません。");
        }
    }
}
