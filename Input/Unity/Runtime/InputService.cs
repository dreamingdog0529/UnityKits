using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputService : IDisposable
    {
        private const uint InitialUpdateStep = 1u;

        private readonly InputActionAsset _asset;
        private readonly bool _ownsAsset;
        private readonly Action _onBeforeUpdate;
        private readonly Dictionary<InputActionMap, MapState> _mapStates = new();
        private readonly List<InputActionMap> _baseMaps = new();
        private readonly List<MapScope> _pushedScopes = new();
        private readonly List<OverlayScope> _overlays = new();
        private readonly List<InputActionMap> _activeMaps = new();
        private readonly ReadOnlyCollection<InputActionMap> _activeMapsView;
        private readonly List<InputActionMap> _desiredMaps = new();
        private readonly List<InputActionMap> _toDisableScratch = new(4);
        private readonly List<InputActionMap> _toEnableScratch = new(4);
        private readonly List<ActionSubscription> _subscriptions = new();

        private uint _currentUpdateStep = InitialUpdateStep;
        private int _suppressCount;
        private int _applyVersion;
        private int _applyDepth;
        private bool _disposed;

        public InputService(
            InputActionAsset asset,
            IInputBindingStore? bindingStore = null,
            bool ownsAsset = false,
            ILogger<InputService>? logger = null
        )
        {
            if (asset == null)
                throw new ArgumentNullException(nameof(asset));

            _asset = asset;
            _ownsAsset = ownsAsset;
            _activeMapsView = new ReadOnlyCollection<InputActionMap>(_activeMaps);
            _onBeforeUpdate = OnBeforeUpdate;

            // コンストラクタで暗黙 I/O を行わず全マップ無効から開始するため、Load と SwitchMap は呼び出し側へ委ねる
            _asset.Disable();

            var actionMaps = _asset.actionMaps;
            for (var i = 0; i < actionMaps.Count; i++)
            {
                _mapStates[actionMaps[i]] = new MapState(this);
            }

            InputSystem.onBeforeUpdate += _onBeforeUpdate;
            Bindings = new InputBindings(
                this,
                _asset,
                bindingStore ?? NullInputBindingStore.Instance,
                logger ?? NullLogger<InputService>.Instance
            );
        }

        public static InputServiceBuilder FromAsset(InputActionAsset asset)
        {
            if (asset == null)
                throw new ArgumentNullException(nameof(asset));

            return new InputServiceBuilder(asset, cloneTemplate: false);
        }

        public static InputServiceBuilder FromTemplate(InputActionAsset template)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            return new InputServiceBuilder(template, cloneTemplate: true);
        }

        public InputActionAsset Asset => _asset;

        public InputBindings Bindings { get; }

        public IReadOnlyList<InputActionMap> ActiveMaps => _activeMapsView;

        public bool IsSuppressed => _suppressCount > 0;

        public event Action? ActiveMapsChanged;

        public event Action<bool>? IsSuppressedChanged;

        internal event Action? Disposing;

        internal bool IsDisposed => _disposed;

        internal uint CurrentUpdateStep
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _currentUpdateStep;
        }

        public InputActionMap GetMap(string mapName)
        {
            ThrowIfDisposed();
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            var map = _asset.FindActionMap(mapName, throwIfNotFound: false);
            if (map is null)
                throw new ArgumentException(
                    $"アクションマップ '{mapName}' がアセットに見つかりません。",
                    nameof(mapName)
                );

            return map;
        }

        public InputButton GetButton(InputAction action)
        {
            ThrowIfDisposed();
            var map = ValidateActionAndGetMap(action);
            return new InputButton(action, GetOrCreateMapState(map));
        }

        public InputButton GetButton(string mapName, string actionName)
        {
            ThrowIfDisposed();
            var action = ResolveAction(mapName, actionName);
            return new InputButton(action, GetOrCreateMapState(action.actionMap!));
        }

        public bool TryGetButton(string mapName, string actionName, out InputButton button)
        {
            ThrowIfDisposed();
            if (TryResolveAction(mapName, actionName, out var action, out var map))
            {
                button = new InputButton(action, GetOrCreateMapState(map));
                return true;
            }

            button = default;
            return false;
        }

        public InputValue<T> GetValue<T>(InputAction action)
            where T : struct
        {
            ThrowIfDisposed();
            var map = ValidateActionAndGetMap(action);
            return new InputValue<T>(action, GetOrCreateMapState(map));
        }

        public InputValue<T> GetValue<T>(string mapName, string actionName)
            where T : struct
        {
            ThrowIfDisposed();
            var action = ResolveAction(mapName, actionName);
            return new InputValue<T>(action, GetOrCreateMapState(action.actionMap!));
        }

        public bool TryGetValue<T>(string mapName, string actionName, out InputValue<T> value)
            where T : struct
        {
            ThrowIfDisposed();
            if (TryResolveAction(mapName, actionName, out var action, out var map))
            {
                value = new InputValue<T>(action, GetOrCreateMapState(map));
                return true;
            }

            value = default;
            return false;
        }

        public InputService SwitchMap(InputActionMap map)
        {
            ThrowIfDisposed();
            ValidateMap(map);

            _baseMaps.Clear();
            _baseMaps.Add(map);
            ApplyEffectiveMaps();
            return this;
        }

        public InputService SwitchMap(string mapName)
        {
            return SwitchMap(GetMap(mapName));
        }

        public InputService SwitchMaps(ReadOnlySpan<InputActionMap> maps)
        {
            ThrowIfDisposed();
            for (var i = 0; i < maps.Length; i++)
            {
                ValidateMap(maps[i]);
            }

            _baseMaps.Clear();
            for (var i = 0; i < maps.Length; i++)
            {
                var map = maps[i];
                if (!ContainsMap(_baseMaps, map))
                    _baseMaps.Add(map);
            }

            ApplyEffectiveMaps();
            return this;
        }

        public IDisposable PushMap(InputActionMap map)
        {
            ThrowIfDisposed();
            ValidateMap(map);

            var scope = new MapScope(this, new[] { map });
            _pushedScopes.Add(scope);
            ApplyEffectiveMaps();
            return scope;
        }

        public IDisposable PushMap(string mapName)
        {
            return PushMap(GetMap(mapName));
        }

        public IDisposable PushMaps(ReadOnlySpan<InputActionMap> maps)
        {
            ThrowIfDisposed();
            for (var i = 0; i < maps.Length; i++)
            {
                ValidateMap(maps[i]);
            }

            InputActionMap[] uniqueMaps;
            if (maps.IsEmpty)
            {
                uniqueMaps = Array.Empty<InputActionMap>();
            }
            else
            {
                var buffer = new List<InputActionMap>(maps.Length);
                for (var i = 0; i < maps.Length; i++)
                {
                    var map = maps[i];
                    if (!ContainsMap(buffer, map))
                        buffer.Add(map);
                }

                uniqueMaps = buffer.ToArray();
            }

            var scope = new MapScope(this, uniqueMaps);
            _pushedScopes.Add(scope);
            ApplyEffectiveMaps();
            return scope;
        }

        public IDisposable EnableOverlayMap(InputActionMap map)
        {
            ThrowIfDisposed();
            ValidateMap(map);

            var overlay = new OverlayScope(this, map);
            _overlays.Add(overlay);
            ApplyEffectiveMaps();
            return overlay;
        }

        public IDisposable EnableOverlayMap(string mapName)
        {
            return EnableOverlayMap(GetMap(mapName));
        }

        public IDisposable Suppress()
        {
            ThrowIfDisposed();

            var scope = new SuppressScope(this);
            _suppressCount++;
            if (_suppressCount == 1)
            {
                ApplyEffectiveMaps();
                if (!_disposed)
                    IsSuppressedChanged?.Invoke(true);
            }

            return scope;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            var disposing = Disposing;
            Disposing = null;
            disposing?.Invoke();

            Bindings.DisposeInternal();

            if (_subscriptions.Count > 0)
            {
                var snapshot = _subscriptions.ToArray();
                _subscriptions.Clear();
                for (var i = 0; i < snapshot.Length; i++)
                {
                    snapshot[i].DetachFromServiceDispose();
                }
            }

            InputSystem.onBeforeUpdate -= _onBeforeUpdate;

            _baseMaps.Clear();
            _pushedScopes.Clear();
            _overlays.Clear();
            _activeMaps.Clear();
            _desiredMaps.Clear();
            _suppressCount = 0;
            ActiveMapsChanged = null;
            IsSuppressedChanged = null;

            if (_asset != null)
            {
                _asset.Disable();

                if (_ownsAsset)
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(_asset);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(_asset);
                    }
                }
            }
        }

        internal void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(InputService));
        }

        internal IDisposable Subscribe(
            InputAction action,
            SubscriptionPhase phase,
            Action<InputAction.CallbackContext> callback,
            CancellationToken cancellationToken
        )
        {
            ThrowIfDisposed();

            if (cancellationToken.IsCancellationRequested)
                return NoOpDisposable.Instance;

            var subscription = new ActionSubscription(this, action, phase, callback);
            subscription.Index = _subscriptions.Count;
            _subscriptions.Add(subscription);
            subscription.Attach();

            if (cancellationToken.CanBeCanceled)
                subscription.RegisterCancellation(cancellationToken);

            return subscription;
        }

        private void Unsubscribe(ActionSubscription subscription)
        {
            var index = subscription.Index;
            if (index < 0 || index >= _subscriptions.Count || !ReferenceEquals(_subscriptions[index], subscription))
                return;

            var lastIndex = _subscriptions.Count - 1;
            if (index != lastIndex)
            {
                var last = _subscriptions[lastIndex];
                _subscriptions[index] = last;
                last.Index = index;
            }

            _subscriptions.RemoveAt(lastIndex);
            subscription.Index = -1;
        }

        private void OnBeforeUpdate()
        {
            unchecked
            {
                _currentUpdateStep++;
            }
        }

        private void PopScope(MapScope scope)
        {
            if (_disposed)
                return;

            if (_pushedScopes.Remove(scope))
                ApplyEffectiveMaps();
        }

        private void RemoveOverlay(OverlayScope overlay)
        {
            if (_disposed)
                return;

            if (_overlays.Remove(overlay))
                ApplyEffectiveMaps();
        }

        private void ReleaseSuppress()
        {
            if (_disposed || _suppressCount <= 0)
                return;

            _suppressCount--;
            if (_suppressCount == 0)
            {
                ApplyEffectiveMaps();
                if (!_disposed)
                    IsSuppressedChanged?.Invoke(false);
            }
        }

        private void ApplyEffectiveMaps()
        {
            _desiredMaps.Clear();

            if (!_disposed && _suppressCount == 0)
            {
                if (_pushedScopes.Count > 0)
                {
                    var topMaps = _pushedScopes[_pushedScopes.Count - 1].Maps;
                    for (var i = 0; i < topMaps.Length; i++)
                    {
                        _desiredMaps.Add(topMaps[i]);
                    }
                }
                else
                {
                    for (var i = 0; i < _baseMaps.Count; i++)
                    {
                        _desiredMaps.Add(_baseMaps[i]);
                    }
                }

                for (var i = 0; i < _overlays.Count; i++)
                {
                    var overlayMap = _overlays[i].Map;
                    if (!ContainsMap(_desiredMaps, overlayMap))
                        _desiredMaps.Add(overlayMap);
                }
            }

            var useScratch = _applyDepth == 0;
            List<InputActionMap>? toDisable = null;
            for (var i = 0; i < _activeMaps.Count; i++)
            {
                var activeMap = _activeMaps[i];
                if (!ContainsMap(_desiredMaps, activeMap))
                {
                    if (toDisable is null)
                    {
                        if (useScratch)
                        {
                            _toDisableScratch.Clear();
                            toDisable = _toDisableScratch;
                        }
                        else
                        {
                            toDisable = new List<InputActionMap>(_activeMaps.Count);
                        }
                    }

                    toDisable.Add(activeMap);
                }
            }

            List<InputActionMap>? toEnable = null;
            for (var i = 0; i < _desiredMaps.Count; i++)
            {
                var desiredMap = _desiredMaps[i];
                if (!ContainsMap(_activeMaps, desiredMap))
                {
                    if (toEnable is null)
                    {
                        if (useScratch)
                        {
                            _toEnableScratch.Clear();
                            toEnable = _toEnableScratch;
                        }
                        else
                        {
                            toEnable = new List<InputActionMap>(_desiredMaps.Count);
                        }
                    }

                    toEnable.Add(desiredMap);
                }
            }

            if (toDisable is null && toEnable is null)
                return;

            var version = ++_applyVersion;
            _activeMaps.Clear();
            for (var i = 0; i < _desiredMaps.Count; i++)
            {
                _activeMaps.Add(_desiredMaps[i]);
            }

            var currentStep = _currentUpdateStep;

            _applyDepth++;
            try
            {
                if (toDisable is not null)
                {
                    for (var i = 0; i < toDisable.Count; i++)
                    {
                        var map = toDisable[i];
                        GetOrCreateMapState(map).ActivatedAtStep = currentStep;
                        map.Disable();
                        if (_applyVersion != version || _disposed)
                            return;
                    }
                }

                if (toEnable is not null)
                {
                    for (var i = 0; i < toEnable.Count; i++)
                    {
                        var map = toEnable[i];
                        GetOrCreateMapState(map).ActivatedAtStep = currentStep;
                        map.Enable();
                        if (_applyVersion != version || _disposed)
                            return;
                    }
                }
            }
            finally
            {
                _applyDepth--;
                if (useScratch)
                {
                    _toDisableScratch.Clear();
                    _toEnableScratch.Clear();
                }
            }

            if (_applyVersion == version && !_disposed)
                ActiveMapsChanged?.Invoke();
        }

        private MapState GetOrCreateMapState(InputActionMap map)
        {
            if (!_mapStates.TryGetValue(map, out var state))
            {
                state = new MapState(this);
                _mapStates[map] = state;
            }

            return state;
        }

        private InputActionMap ValidateActionAndGetMap(InputAction action)
        {
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            var map = action.actionMap;
            if (map is null || !ReferenceEquals(map.asset, _asset))
                throw new ArgumentException(
                    "指定されたアクションはこのサービスのアセットに属していません。",
                    nameof(action)
                );

            return map;
        }

        private void ValidateMap(InputActionMap map)
        {
            if (map is null)
                throw new ArgumentNullException(nameof(map));
            if (!ReferenceEquals(map.asset, _asset))
                throw new ArgumentException(
                    "指定されたアクションマップはこのサービスのアセットに属していません。",
                    nameof(map)
                );
        }

        private InputAction ResolveAction(string mapName, string actionName)
        {
            var map = GetMap(mapName);
            if (actionName is null)
                throw new ArgumentNullException(nameof(actionName));
            if (string.IsNullOrWhiteSpace(actionName))
                throw new ArgumentException("アクション名が空または空白のみです。", nameof(actionName));

            var action = map.FindAction(actionName, throwIfNotFound: false);
            if (action is null)
                throw new ArgumentException(
                    $"アクション '{actionName}' がマップ '{mapName}' に見つかりません。",
                    nameof(actionName)
                );

            return action;
        }

        private bool TryResolveAction(string mapName, string actionName, out InputAction action, out InputActionMap map)
        {
            if (string.IsNullOrWhiteSpace(mapName) || string.IsNullOrWhiteSpace(actionName))
            {
                action = null!;
                map = null!;
                return false;
            }

            var foundMap = _asset.FindActionMap(mapName, throwIfNotFound: false);
            if (foundMap is null)
            {
                action = null!;
                map = null!;
                return false;
            }

            var foundAction = foundMap.FindAction(actionName, throwIfNotFound: false);
            if (foundAction is null)
            {
                action = null!;
                map = null!;
                return false;
            }

            action = foundAction;
            map = foundMap;
            return true;
        }

        private static bool ContainsMap(List<InputActionMap> list, InputActionMap target)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                    return true;
            }

            return false;
        }

        internal enum SubscriptionPhase
        {
            Started,
            Performed,
            Canceled,
        }

        private sealed class NullInputBindingStore : IInputBindingStore
        {
            internal static NullInputBindingStore Instance { get; } = new();

            private NullInputBindingStore() { }

            public string? LoadOverridesJson() => null;

            public void SaveOverridesJson(string overridesJson) { }

            public void Clear() { }
        }

        private sealed class MapScope : IDisposable
        {
            private InputService? _service;

            internal MapScope(InputService service, InputActionMap[] maps)
            {
                _service = service;
                Maps = maps;
            }

            internal InputActionMap[] Maps { get; }

            public void Dispose()
            {
                var service = Interlocked.Exchange(ref _service, null);
                service?.PopScope(this);
            }
        }

        private sealed class OverlayScope : IDisposable
        {
            private InputService? _service;

            internal OverlayScope(InputService service, InputActionMap map)
            {
                _service = service;
                Map = map;
            }

            internal InputActionMap Map { get; }

            public void Dispose()
            {
                var service = Interlocked.Exchange(ref _service, null);
                service?.RemoveOverlay(this);
            }
        }

        private sealed class SuppressScope : IDisposable
        {
            private InputService? _service;

            internal SuppressScope(InputService service)
            {
                _service = service;
            }

            public void Dispose()
            {
                var service = Interlocked.Exchange(ref _service, null);
                service?.ReleaseSuppress();
            }
        }

        private sealed class ActionSubscription : IDisposable
        {
            private readonly InputAction _action;
            private readonly SubscriptionPhase _phase;
            private readonly Action<InputAction.CallbackContext> _callback;
            private InputService? _service;
            private CancellationTokenRegistration _tokenRegistration;
            private int _disposed;

            internal ActionSubscription(
                InputService service,
                InputAction action,
                SubscriptionPhase phase,
                Action<InputAction.CallbackContext> callback
            )
            {
                _service = service;
                _action = action;
                _phase = phase;
                _callback = callback;
                Index = -1;
            }

            internal int Index { get; set; }

            internal void Attach()
            {
                switch (_phase)
                {
                    case SubscriptionPhase.Started:
                        _action.started += _callback;
                        break;
                    case SubscriptionPhase.Performed:
                        _action.performed += _callback;
                        break;
                    case SubscriptionPhase.Canceled:
                        _action.canceled += _callback;
                        break;
                }
            }

            internal void RegisterCancellation(CancellationToken cancellationToken)
            {
                _tokenRegistration = cancellationToken.Register(
                    static state => ((ActionSubscription)state!).Dispose(),
                    this
                );
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                DetachAction();
                _tokenRegistration.Dispose();

                var service = Interlocked.Exchange(ref _service, null);
                service?.Unsubscribe(this);
            }

            internal void DetachFromServiceDispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                DetachAction();
                _tokenRegistration.Dispose();
                Interlocked.Exchange(ref _service, null);
                Index = -1;
            }

            private void DetachAction()
            {
                switch (_phase)
                {
                    case SubscriptionPhase.Started:
                        _action.started -= _callback;
                        break;
                    case SubscriptionPhase.Performed:
                        _action.performed -= _callback;
                        break;
                    case SubscriptionPhase.Canceled:
                        _action.canceled -= _callback;
                        break;
                }
            }
        }
    }
}
