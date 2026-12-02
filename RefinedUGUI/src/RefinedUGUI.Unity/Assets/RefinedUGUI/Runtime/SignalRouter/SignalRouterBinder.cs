#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using System.Collections.Generic;
using R3;
using UnityKits.SignalRouter.Adapter.Unity;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    public sealed class SignalRouterBinder : IDisposable
    {
        private readonly ControlCatalog _catalog;
        private readonly List<Binding> _bindings = new();
        private readonly Dictionary<RefinedToggle, string> _toggleIds = new();
        private readonly Dictionary<RefinedToggleGroup, ToggleGroupControl> _groupControls = new();
        private bool _disposed;

        public SignalRouterBinder(ControlCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public IDisposable BindButton(string id, Pressable target, string label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));

            var control = new PressableControl(id, target, label);
            var binding = new Binding(this, control);
            var stateSubscription = target.IsInteractableInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlockedInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggle(string id, RefinedToggle target, string label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (_toggleIds.ContainsKey(target))
                throw new InvalidOperationException("The toggle is already bound: " + id);

            var control = new ToggleControl(id, target, label);
            var binding = new Binding(this, control);
            var isOnSubscription = target.IsOnState.Skip(1).Subscribe(_ => binding.Refresh());
            var stateSubscription = target.IsInteractableInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlockedInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                isOnSubscription.Dispose();
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _toggleIds.Add(target, id);
            _bindings.Add(binding);
            RefreshGroupOf(target);
            return binding;
        }

        public IDisposable BindSlider(string id, RefinedSlider target, string label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));

            var control = new SliderControl(id, target, label);
            var binding = new Binding(this, control);
            var valueSubscription = target.ValueState.Skip(1).Subscribe(_ => binding.Refresh());
            var stateSubscription = target.IsInteractableInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlockedInHierarchyState.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                valueSubscription.Dispose();
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggleGroup(string id, RefinedToggleGroup target, string label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (_groupControls.ContainsKey(target))
                throw new InvalidOperationException("The toggle group is already bound: " + id);
            if (!HasBoundMember(target))
                throw new InvalidOperationException("The toggle group has no bound member: bind a member toggle before binding the group.");

            var control = new ToggleGroupControl(id, target, label, ResolveToggleId);
            var binding = new Binding(this, control);
            var selectionSubscription = target.SelectedToggleState.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), selectionSubscription.Dispose);
            _groupControls.Add(target, control);
            _bindings.Add(binding);
            return binding;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var binding in _bindings.ToArray())
            {
                binding.Dispose();
            }

            _bindings.Clear();
            _toggleIds.Clear();
            _groupControls.Clear();
        }

        private string ResolveToggleId(RefinedToggle toggle)
        {
            return _toggleIds.TryGetValue(toggle, out var id) ? id : null;
        }

        private bool HasBoundMember(RefinedToggleGroup group)
        {
            foreach (var member in group.Members)
            {
                if (_toggleIds.ContainsKey(member))
                {
                    return true;
                }
            }

            return false;
        }

        private void RefreshGroupOf(RefinedToggle toggle)
        {
            var group = toggle.Group;
            if (group != null && _groupControls.TryGetValue(group, out var control) && HasBoundMember(group))
            {
                _catalog.Refresh(control);
            }
        }

        private void Release(Binding binding)
        {
            _bindings.Remove(binding);
            switch (binding.Control)
            {
                case ToggleControl toggleControl:
                    _toggleIds.Remove(toggleControl.Target);
                    RefreshGroupOf(toggleControl.Target);
                    break;
                case ToggleGroupControl groupControl:
                    _groupControls.Remove(groupControl.Target);
                    break;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SignalRouterBinder));
        }

        private sealed class Binding : IDisposable
        {
            private readonly SignalRouterBinder _owner;
            private readonly List<Action> _unsubscribers = new();
            private IDisposable _registration;
            private bool _disposed;

            internal Binding(SignalRouterBinder owner, IControl control)
            {
                _owner = owner;
                Control = control;
            }

            internal IControl Control { get; }

            internal void Track(IDisposable registration, Action unsubscribe)
            {
                _registration = registration;
                _unsubscribers.Add(unsubscribe);
            }

            internal void Refresh()
            {
                if (!_disposed)
                {
                    _owner._catalog.Refresh(Control);
                }
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                foreach (var unsubscribe in _unsubscribers)
                {
                    unsubscribe();
                }

                _unsubscribers.Clear();
                _registration?.Dispose();
                _registration = null;
                _owner.Release(this);
            }
        }
    }
}
#endif
