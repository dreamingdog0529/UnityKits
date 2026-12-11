using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using Microsoft.Extensions.Logging;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Users;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input
{
    public sealed partial class InputSession : IDisposable
    {
        private const int MinSlotIndex = 0;

        private static int _packageListenCount;
        private static int _staticGeneration;

        private readonly InputActionAsset _template;
        private readonly InputPlayer?[] _slots;
        private readonly List<InputPlayer> _activePlayers;
        private readonly ReadOnlyCollection<InputPlayer> _activePlayersView;
        private readonly KeyboardMousePolicy _keyboardMousePolicy;
        private readonly DeviceReconnectPolicy _reconnectPolicy;
        private readonly Func<int, IInputBindingStore?>? _bindingStoreFactory;
        private readonly Func<int, IInputAdjustmentStore?>? _adjustmentStoreFactory;
        private readonly Func<int, ILogger<InputService>?>? _playerLoggerFactory;
        private readonly Action<InputServiceBuilder, int>? _configurePlayer;
        private readonly List<JoiningScope> _joiningScopes = new();
        private readonly List<SuppressAllScope> _suppressScopes = new();
        private readonly Dictionary<InputPlayer, PlayerEventBinding> _playerEventBindings = new();
        private readonly Action<InputControl, InputEventPtr> _onUnpairedDeviceUsed;
        private readonly Action<InputDevice, InputDeviceChange> _onDeviceChange;

        private int _joiningScopeCount;
        private int _listenGeneration;
        private bool _unpairedListenerActive;
        private bool _deviceChangeHooked;
        private bool _disposed;

        internal InputSession(
            InputActionAsset template,
            int maxPlayers,
            KeyboardMousePolicy keyboardMousePolicy,
            DeviceReconnectPolicy reconnectPolicy,
            Func<int, IInputBindingStore?>? bindingStoreFactory,
            Func<int, IInputAdjustmentStore?>? adjustmentStoreFactory,
            Func<int, ILogger<InputService>?>? playerLoggerFactory,
            Action<InputServiceBuilder, int>? configurePlayer
        )
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            if (maxPlayers < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(maxPlayers),
                    maxPlayers,
                    "1 以上のプレイヤー数が必要です。"
                );

            _template = template;
            _slots = new InputPlayer?[maxPlayers];
            _activePlayers = new List<InputPlayer>(maxPlayers);
            _activePlayersView = new ReadOnlyCollection<InputPlayer>(_activePlayers);
            _keyboardMousePolicy = keyboardMousePolicy;
            _reconnectPolicy = reconnectPolicy;
            _bindingStoreFactory = bindingStoreFactory;
            _adjustmentStoreFactory = adjustmentStoreFactory;
            _playerLoggerFactory = playerLoggerFactory;
            _configurePlayer = configurePlayer;

            _onUnpairedDeviceUsed = OnUnpairedDeviceUsed;
            _onDeviceChange = OnDeviceChange;

            InputSystem.onDeviceChange += _onDeviceChange;
            _deviceChangeHooked = true;
        }

        public static InputSessionBuilder FromTemplate(InputActionAsset template)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            return new InputSessionBuilder(template);
        }

        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        [OnCodeUnloading]
        internal static void ResetStaticState()
        {
            _staticGeneration++;
            if (_packageListenCount <= 0)
                return;

            var toDecrement = _packageListenCount;
            _packageListenCount = 0;

            var remaining = InputUser.listenForUnpairedDeviceActivity - toDecrement;
            InputUser.listenForUnpairedDeviceActivity = remaining > 0 ? remaining : 0;
        }

        public int MaxPlayers => _slots.Length;

        public int PlayerCount => _activePlayers.Count;

        public IReadOnlyList<InputPlayer> Players => _activePlayersView;

        public bool IsJoiningEnabled => _joiningScopeCount > 0;

        internal bool IsDisposed => _disposed;

        internal event Action? Disposing;

        public event Action<InputPlayer>? PlayerJoined;

        public event Action<InputPlayer>? PlayerLeft;

        public event Action<InputPlayer, InputDevice>? PlayerDeviceLost;

        public event Action<InputPlayer, InputDevice>? PlayerDeviceRegained;

        public InputPlayer? GetPlayer(int playerIndex)
        {
            ThrowIfDisposed();

            if (playerIndex < MinSlotIndex || playerIndex >= _slots.Length)
                return null;

            return _slots[playerIndex];
        }

        public InputPlayer? FindPlayerByDevice(InputDevice device)
        {
            ThrowIfDisposed();
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            for (var i = 0; i < _slots.Length; i++)
            {
                var player = _slots[i];
                if (player is not null && player.Input.Devices.ContainsAssignedOrLostDevice(device))
                    return player;
            }

            return null;
        }

        public InputPlayer Join(InputDevice device, int? preferredSlot = null)
        {
            ThrowIfDisposed();
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            return Join(new[] { device }, preferredSlot);
        }

        public InputPlayer Join(ReadOnlySpan<InputDevice> devices, int? preferredSlot = null)
        {
            ThrowIfDisposed();
            ValidateDevicesNotNull(devices);

            if (preferredSlot.HasValue && (preferredSlot.Value < MinSlotIndex || preferredSlot.Value >= _slots.Length))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(preferredSlot),
                    preferredSlot.Value,
                    "指定されたスロット番号が有効範囲外です。"
                );
            }

            if (!TryJoinCore(devices, preferredSlot, out var player, out var failureReason))
                throw new InvalidOperationException(failureReason);

            return player!;
        }

        public bool TryJoin(InputDevice device, out InputPlayer? player, int? preferredSlot = null)
        {
            ThrowIfDisposed();
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            return TryJoin(new[] { device }, out player, preferredSlot);
        }

        public bool TryJoin(ReadOnlySpan<InputDevice> devices, out InputPlayer? player, int? preferredSlot = null)
        {
            ThrowIfDisposed();
            ValidateDevicesNotNull(devices);

            if (preferredSlot.HasValue && (preferredSlot.Value < MinSlotIndex || preferredSlot.Value >= _slots.Length))
            {
                player = null;
                return false;
            }

            return TryJoinCore(devices, preferredSlot, out player, out _);
        }

        public void Leave(InputPlayer player)
        {
            ThrowIfDisposed();
            if (player is null)
                throw new ArgumentNullException(nameof(player));

            var index = player.PlayerIndex;
            if (index < MinSlotIndex || index >= _slots.Length || !ReferenceEquals(_slots[index], player))
                return;

            LeaveSlot(index);
        }

        public void Leave(int playerIndex)
        {
            ThrowIfDisposed();
            if (playerIndex < MinSlotIndex || playerIndex >= _slots.Length || _slots[playerIndex] is null)
                return;

            LeaveSlot(playerIndex);
        }

        public IDisposable EnableJoining(string? joinControlPath = null)
        {
            ThrowIfDisposed();

            var normalizedPath = string.IsNullOrWhiteSpace(joinControlPath) ? null : joinControlPath;
            var scope = new JoiningScope(this, normalizedPath);
            _joiningScopes.Add(scope);
            _joiningScopeCount++;
            UpdateUnpairedDeviceListening();
            return scope;
        }

        public void ReassignDevice(InputPlayer player, InputDevice device, bool transferFromOtherPlayer = false)
        {
            ThrowIfDisposed();
            if (player is null)
                throw new ArgumentNullException(nameof(player));
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            ReassignDevices(player, new[] { device }, transferFromOtherPlayer);
        }

        public void ReassignDevices(
            InputPlayer player,
            ReadOnlySpan<InputDevice> devices,
            bool transferFromOtherPlayer = false
        )
        {
            ThrowIfDisposed();
            if (player is null)
                throw new ArgumentNullException(nameof(player));
            ValidateDevicesNotNull(devices);

            if (!IsActiveMember(player))
                throw new InvalidOperationException("指定されたプレイヤーはこのセッションに所属していません。");

            if (
                !TryResolveDeviceSet(
                    devices,
                    targetPlayer: player,
                    transferFromOtherPlayer,
                    out var resolvedDevices,
                    out var devicesToTransfer,
                    out var failureReason
                )
            )
            {
                throw new InvalidOperationException(failureReason);
            }

            if (devicesToTransfer is not null)
            {
                for (var i = 0; i < devicesToTransfer.Count; i++)
                {
                    var transfer = devicesToTransfer[i];
                    transfer.Owner.Input.Devices.UnpairDeviceInternal(transfer.Device);
                }
            }

            player.Input.Devices.ReplaceDevicesInternal(resolvedDevices.ToArray());
            UpdateUnpairedDeviceListening();
        }

        public IDisposable SuppressAll()
        {
            ThrowIfDisposed();

            var scope = new SuppressAllScope(this);
            try
            {
                for (var i = 0; i < _activePlayers.Count; i++)
                {
                    var player = _activePlayers[i];
                    scope.AddHandle(player, player.Input.Suppress());
                }

                _suppressScopes.Add(scope);
                return scope;
            }
            catch
            {
                scope.DisposeWithoutNotify();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            var disposing = Disposing;
            Disposing = null;
            try
            {
                disposing?.Invoke();
            }
            finally
            {
                _joiningScopes.Clear();
                _joiningScopeCount = 0;
                UpdateUnpairedDeviceListening();

                if (_deviceChangeHooked)
                {
                    InputSystem.onDeviceChange -= _onDeviceChange;
                    _deviceChangeHooked = false;
                }

                for (var i = 0; i < _suppressScopes.Count; i++)
                {
                    _suppressScopes[i].DisposeWithoutNotify();
                }

                _suppressScopes.Clear();

                for (var i = 0; i < _slots.Length; i++)
                {
                    var player = _slots[i];
                    if (player is null)
                        continue;

                    _slots[i] = null;
                    DetachPlayerEvents(player);
                    player.MarkLeft();
                    player.Input.Dispose();
                }

                _activePlayers.Clear();
                _playerEventBindings.Clear();

                PlayerJoined = null;
                PlayerLeft = null;
                PlayerDeviceLost = null;
                PlayerDeviceRegained = null;
            }
        }

        private bool TryJoinCore(
            ReadOnlySpan<InputDevice> devices,
            int? preferredSlot,
            out InputPlayer? player,
            out string failureReason
        )
        {
            player = null;

            var slotIndex = FindAvailableSlot(preferredSlot, out failureReason);
            if (slotIndex < MinSlotIndex)
                return false;

            if (
                !TryResolveDeviceSet(
                    devices,
                    targetPlayer: null,
                    transferFromOtherPlayer: false,
                    out var resolvedDevices,
                    out _,
                    out failureReason
                )
            )
            {
                return false;
            }

            InputService? service = null;
            InputPlayer? createdPlayer = null;
            var addedHandles = new List<(SuppressAllScope Scope, InputPlayer Player)>();

            try
            {
                var builder = InputService
                    .FromTemplate(_template)
                    .AsSessionManaged()
                    .WithDeviceMode(InputDeviceMode.Assigned);

                var bindingStore = _bindingStoreFactory?.Invoke(slotIndex);
                if (bindingStore is not null)
                    builder.WithBindingStore(bindingStore);

                var adjustmentStore = _adjustmentStoreFactory?.Invoke(slotIndex);
                if (adjustmentStore is not null)
                    builder.WithAdjustmentStore(adjustmentStore);

                var logger = _playerLoggerFactory?.Invoke(slotIndex);
                if (logger is not null)
                    builder.WithLogger(logger);

                _configurePlayer?.Invoke(builder, slotIndex);

                // プレイヤー設定コールバックでモードが変更されてもセッション管理の割り当て制約を維持する
                builder.AsSessionManaged().WithDeviceMode(InputDeviceMode.Assigned);

                service = builder.Build();
                service.Devices.PairDevicesInternal(resolvedDevices.ToArray());

                createdPlayer = new InputPlayer(slotIndex, service);
                _slots[slotIndex] = createdPlayer;
                InsertActivePlayerInSlotOrder(createdPlayer);
                AttachPlayerEvents(createdPlayer);

                for (var i = 0; i < _suppressScopes.Count; i++)
                {
                    var suppressScope = _suppressScopes[i];
                    suppressScope.AddHandle(createdPlayer, service.Suppress());
                    addedHandles.Add((suppressScope, createdPlayer));
                }

                UpdateUnpairedDeviceListening();
            }
            catch
            {
                for (var i = 0; i < addedHandles.Count; i++)
                {
                    addedHandles[i].Scope.RemoveAndDisposeHandle(addedHandles[i].Player);
                }

                if (createdPlayer is not null)
                {
                    DetachPlayerEvents(createdPlayer);
                    _activePlayers.Remove(createdPlayer);
                    if (ReferenceEquals(_slots[slotIndex], createdPlayer))
                        _slots[slotIndex] = null;
                    createdPlayer.MarkLeft();
                }

                service?.Dispose();
                throw;
            }

            player = createdPlayer;
            PlayerJoined?.Invoke(createdPlayer);
            return true;
        }

        private void LeaveSlot(int slotIndex)
        {
            var player = _slots[slotIndex];
            if (player is null)
                return;

            _slots[slotIndex] = null;
            _activePlayers.Remove(player);
            DetachPlayerEvents(player);

            for (var i = 0; i < _suppressScopes.Count; i++)
            {
                _suppressScopes[i].RemoveAndDisposeHandle(player);
            }

            player.MarkLeft();
            player.Input.Dispose();
            UpdateUnpairedDeviceListening();

            PlayerLeft?.Invoke(player);
        }

        private int FindAvailableSlot(int? preferredSlot, out string failureReason)
        {
            if (preferredSlot.HasValue)
            {
                var index = preferredSlot.Value;
                if (_slots[index] is not null)
                {
                    failureReason = $"指定されたスロット {index} は既に使用中です。";
                    return -1;
                }

                failureReason = string.Empty;
                return index;
            }

            for (var i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] is null)
                {
                    failureReason = string.Empty;
                    return i;
                }
            }

            failureReason = "空きプレイヤースロットがありません。";
            return -1;
        }

        private bool TryResolveDeviceSet(
            ReadOnlySpan<InputDevice> requestedDevices,
            InputPlayer? targetPlayer,
            bool transferFromOtherPlayer,
            out List<InputDevice> resolvedDevices,
            out List<(InputPlayer Owner, InputDevice Device)>? devicesToTransfer,
            out string failureReason
        )
        {
            resolvedDevices = new List<InputDevice>(requestedDevices.Length + 1);
            devicesToTransfer = null;

            if (requestedDevices.IsEmpty)
            {
                failureReason = "割り当てるデバイスが指定されていません。";
                return false;
            }

            var includesKeyboard = false;
            var includesMouse = false;

            for (var i = 0; i < requestedDevices.Length; i++)
            {
                var device = requestedDevices[i];
                if (OnScreenDevicePool.IsOnScreenDevice(device))
                {
                    failureReason = "オンスクリーン仮想デバイスはプレイヤーへ割り当てできません。";
                    return false;
                }

                if (_keyboardMousePolicy == KeyboardMousePolicy.Disallowed && (device is Keyboard or Mouse))
                {
                    failureReason = "現在のポリシーではキーボードおよびマウスの使用が許可されていません。";
                    return false;
                }

                if (device is Keyboard)
                    includesKeyboard = true;
                else if (device is Mouse)
                    includesMouse = true;

                if (!ContainsDevice(resolvedDevices, device))
                    resolvedDevices.Add(device);
            }

            if (_keyboardMousePolicy == KeyboardMousePolicy.SinglePlayerPair && (includesKeyboard || includesMouse))
            {
                var existingKmOwner = FindKeyboardOrMouseOwner(excludePlayer: targetPlayer);
                if (existingKmOwner is not null)
                {
                    if (!transferFromOtherPlayer)
                    {
                        failureReason = "キーボードまたはマウスは既に他のプレイヤーに割り当てられています。";
                        return false;
                    }

                    // SinglePlayerPair ではキーボードとマウスを 1 組として扱うため、移譲時に相方が旧プレイヤーに残らないようにする
                    CollectKeyboardMouseFromPlayer(existingKmOwner, resolvedDevices);
                }

                if (!HasDeviceOfType<Mouse>(resolvedDevices))
                {
                    var companionMouse = FindAvailableCompanionDevice<Mouse>(
                        excludePlayer: targetPlayer,
                        allowOwnedBy: existingKmOwner
                    );
                    if (companionMouse is not null)
                        resolvedDevices.Add(companionMouse);
                }

                if (!HasDeviceOfType<Keyboard>(resolvedDevices))
                {
                    var companionKeyboard = FindAvailableCompanionDevice<Keyboard>(
                        excludePlayer: targetPlayer,
                        allowOwnedBy: existingKmOwner
                    );
                    if (companionKeyboard is not null)
                        resolvedDevices.Add(companionKeyboard);
                }
            }

            for (var i = 0; i < resolvedDevices.Count; i++)
            {
                var device = resolvedDevices[i];
                if (_keyboardMousePolicy == KeyboardMousePolicy.SharedKeyboard && device is Keyboard)
                    continue;

                var owner = FindOwnerExcept(device, excludePlayer: targetPlayer);
                if (owner is null)
                    continue;

                if (!transferFromOtherPlayer)
                {
                    failureReason = $"デバイス '{device.name}' は既に他のプレイヤーに割り当てられています。";
                    return false;
                }

                devicesToTransfer ??= new List<(InputPlayer Owner, InputDevice Device)>(2);
                devicesToTransfer.Add((owner, device));
            }

            failureReason = string.Empty;
            return true;
        }

        private InputPlayer? FindKeyboardOrMouseOwner(InputPlayer? excludePlayer)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                var player = _slots[i];
                if (player is null || ReferenceEquals(player, excludePlayer))
                    continue;

                if (player.Input.Devices.HasDeviceOfType<Keyboard>() || player.Input.Devices.HasDeviceOfType<Mouse>())
                    return player;
            }

            return null;
        }

        private InputPlayer? FindOwnerExcept(InputDevice device, InputPlayer? excludePlayer)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                var player = _slots[i];
                if (player is null || ReferenceEquals(player, excludePlayer))
                    continue;

                if (player.Input.Devices.ContainsAssignedOrLostDevice(device))
                    return player;
            }

            return null;
        }

        private TDevice? FindAvailableCompanionDevice<TDevice>(InputPlayer? excludePlayer, InputPlayer? allowOwnedBy)
            where TDevice : InputDevice
        {
            var allDevices = InputSystem.devices;
            for (var i = 0; i < allDevices.Count; i++)
            {
                if (allDevices[i] is not TDevice candidate || !candidate.added)
                    continue;

                if (OnScreenDevicePool.IsOnScreenDevice(candidate))
                    continue;

                var owner = FindOwnerExcept(candidate, excludePlayer);
                if (owner is null || ReferenceEquals(owner, allowOwnedBy))
                    return candidate;
            }

            return null;
        }

        private static void CollectKeyboardMouseFromPlayer(InputPlayer owner, List<InputDevice> targetList)
        {
            var assigned = owner.Input.Devices.AssignedDevices;
            for (var i = 0; i < assigned.Count; i++)
            {
                var device = assigned[i];
                if ((device is Keyboard or Mouse) && !ContainsDevice(targetList, device))
                    targetList.Add(device);
            }

            var lost = owner.Input.Devices.LostDevices;
            for (var i = 0; i < lost.Count; i++)
            {
                var device = lost[i];
                if ((device is Keyboard or Mouse) && !ContainsDevice(targetList, device))
                    targetList.Add(device);
            }
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (_disposed || device is null)
                return;

            if (change != InputDeviceChange.Added && change != InputDeviceChange.Reconnected)
                return;

            if (OnScreenDevicePool.IsOnScreenDevice(device))
                return;

            TryPairCompanionKeyboardOrMouse(device);
        }

        private bool TryPairCompanionKeyboardOrMouse(InputDevice device)
        {
            if (_keyboardMousePolicy != KeyboardMousePolicy.SinglePlayerPair)
                return false;

            if (device is Mouse)
            {
                var existingOwner = FindOwnerExcept(device, excludePlayer: null);
                if (existingOwner is not null)
                    return false;

                for (var i = 0; i < _slots.Length; i++)
                {
                    var player = _slots[i];
                    if (player is null)
                        continue;

                    if (
                        player.Input.Devices.HasDeviceOfType<Keyboard>()
                        && !player.Input.Devices.HasDeviceOfType<Mouse>()
                    )
                    {
                        player.Input.Devices.PairDeviceInternal(device);
                        return true;
                    }
                }
            }
            else if (device is Keyboard)
            {
                var existingOwner = FindOwnerExcept(device, excludePlayer: null);
                if (existingOwner is not null)
                    return false;

                for (var i = 0; i < _slots.Length; i++)
                {
                    var player = _slots[i];
                    if (player is null)
                        continue;

                    if (
                        player.Input.Devices.HasDeviceOfType<Mouse>()
                        && !player.Input.Devices.HasDeviceOfType<Keyboard>()
                    )
                    {
                        player.Input.Devices.PairDeviceInternal(device);
                        return true;
                    }
                }
            }

            return false;
        }

        private void OnUnpairedDeviceUsed(InputControl control, InputEventPtr eventPtr)
        {
            if (_disposed || control is null)
                return;

            var device = control.device;
            if (device is null || OnScreenDevicePool.IsOnScreenDevice(device))
                return;

            // SinglePlayerPair の相方自動紐づけを ClaimNextUnpairedForLostPlayer より優先する
            if (TryPairCompanionKeyboardOrMouse(device))
                return;

            if (_reconnectPolicy == DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer && control is ButtonControl)
            {
                var lostPlayer = FindFirstLostPlayer();
                if (lostPlayer is not null)
                {
                    if (
                        TryResolveDeviceSet(
                            new[] { device },
                            targetPlayer: lostPlayer,
                            transferFromOtherPlayer: false,
                            out var resolvedDevices,
                            out _,
                            out _
                        )
                    )
                    {
                        lostPlayer.Input.Devices.ReplaceDevicesInternal(
                            resolvedDevices.ToArray(),
                            regainedDevice: device
                        );
                        UpdateUnpairedDeviceListening();
                        return;
                    }
                }
            }

            if (_joiningScopeCount <= 0)
                return;

            if (!MatchesAnyJoiningScope(control))
                return;

            TryJoin(device, out _);
        }

        private bool MatchesAnyJoiningScope(InputControl control)
        {
            for (var i = 0; i < _joiningScopes.Count; i++)
            {
                var path = _joiningScopes[i].JoinControlPath;
                if (path is null)
                {
                    if (control is ButtonControl)
                        return true;
                }
                else if (InputControlPath.Matches(path, control))
                {
                    return true;
                }
            }

            return false;
        }

        private InputPlayer? FindFirstLostPlayer()
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                var player = _slots[i];
                if (player is not null && player.IsDeviceLost)
                    return player;
            }

            return null;
        }

        private bool HasAnyLostPlayer()
        {
            return FindFirstLostPlayer() is not null;
        }

        private void UpdateUnpairedDeviceListening()
        {
            var shouldListen =
                !_disposed
                && (
                    _joiningScopeCount > 0
                    || (_reconnectPolicy == DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer && HasAnyLostPlayer())
                );

            if (shouldListen && !_unpairedListenerActive)
            {
                InputUser.onUnpairedDeviceUsed += _onUnpairedDeviceUsed;
                _listenGeneration = AcquireUnpairedDeviceListening();
                _unpairedListenerActive = true;
            }
            else if (!shouldListen && _unpairedListenerActive)
            {
                InputUser.onUnpairedDeviceUsed -= _onUnpairedDeviceUsed;
                ReleaseUnpairedDeviceListening(_listenGeneration);
                _unpairedListenerActive = false;
            }
        }

        private static int AcquireUnpairedDeviceListening()
        {
            ++InputUser.listenForUnpairedDeviceActivity;
            _packageListenCount++;
            return _staticGeneration;
        }

        private static void ReleaseUnpairedDeviceListening(int generation)
        {
            if (generation != _staticGeneration || _packageListenCount <= 0)
                return;

            _packageListenCount--;
            if (InputUser.listenForUnpairedDeviceActivity > 0)
                --InputUser.listenForUnpairedDeviceActivity;
        }

        private void AttachPlayerEvents(InputPlayer player)
        {
            var binding = new PlayerEventBinding(
                device =>
                {
                    if (_disposed || !player.IsActive)
                        return;

                    UpdateUnpairedDeviceListening();
                    PlayerDeviceLost?.Invoke(player, device);
                },
                device =>
                {
                    if (_disposed || !player.IsActive)
                        return;

                    UpdateUnpairedDeviceListening();
                    PlayerDeviceRegained?.Invoke(player, device);
                }
            );

            _playerEventBindings[player] = binding;
            player.Input.Devices.DeviceLost += binding.OnLost;
            player.Input.Devices.DeviceRegained += binding.OnRegained;
        }

        private void DetachPlayerEvents(InputPlayer player)
        {
            if (!_playerEventBindings.TryGetValue(player, out var binding))
                return;

            _playerEventBindings.Remove(player);
            player.Input.Devices.DeviceLost -= binding.OnLost;
            player.Input.Devices.DeviceRegained -= binding.OnRegained;
        }

        private void InsertActivePlayerInSlotOrder(InputPlayer player)
        {
            var targetIndex = player.PlayerIndex;
            for (var i = 0; i < _activePlayers.Count; i++)
            {
                if (_activePlayers[i].PlayerIndex > targetIndex)
                {
                    _activePlayers.Insert(i, player);
                    return;
                }
            }

            _activePlayers.Add(player);
        }

        private bool IsActiveMember(InputPlayer player)
        {
            var index = player.PlayerIndex;
            return index >= MinSlotIndex
                && index < _slots.Length
                && ReferenceEquals(_slots[index], player)
                && player.IsActive;
        }

        private void ReleaseJoiningScope(JoiningScope scope)
        {
            if (_disposed)
                return;

            if (_joiningScopes.Remove(scope))
            {
                _joiningScopeCount--;
                UpdateUnpairedDeviceListening();
            }
        }

        private void ReleaseSuppressScope(SuppressAllScope scope)
        {
            if (_disposed)
                return;

            _suppressScopes.Remove(scope);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(InputSession));
        }

        private static void ValidateDevicesNotNull(ReadOnlySpan<InputDevice> devices)
        {
            for (var i = 0; i < devices.Length; i++)
            {
                if (devices[i] is null)
                    throw new ArgumentException("デバイス配列に null を含めることはできません。", nameof(devices));
            }
        }

        private static bool ContainsDevice(List<InputDevice> list, InputDevice target)
        {
            var targetId = target.deviceId;
            for (var i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target) || list[i].deviceId == targetId)
                    return true;
            }

            return false;
        }

        private static bool HasDeviceOfType<TDevice>(List<InputDevice> list)
            where TDevice : InputDevice
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is TDevice)
                    return true;
            }

            return false;
        }

        private sealed class PlayerEventBinding
        {
            internal PlayerEventBinding(Action<InputDevice> onLost, Action<InputDevice> onRegained)
            {
                OnLost = onLost;
                OnRegained = onRegained;
            }

            internal Action<InputDevice> OnLost { get; }

            internal Action<InputDevice> OnRegained { get; }
        }

        private sealed class JoiningScope : IDisposable
        {
            private InputSession? _session;

            internal JoiningScope(InputSession session, string? joinControlPath)
            {
                _session = session;
                JoinControlPath = joinControlPath;
            }

            internal string? JoinControlPath { get; }

            public void Dispose()
            {
                var session = Interlocked.Exchange(ref _session, null);
                session?.ReleaseJoiningScope(this);
            }
        }

        private sealed class SuppressAllScope : IDisposable
        {
            private readonly List<(InputPlayer Player, IDisposable Handle)> _handles = new();
            private InputSession? _session;

            internal SuppressAllScope(InputSession session)
            {
                _session = session;
            }

            internal void AddHandle(InputPlayer player, IDisposable handle)
            {
                _handles.Add((player, handle));
            }

            internal void RemoveAndDisposeHandle(InputPlayer player)
            {
                for (var i = _handles.Count - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(_handles[i].Player, player))
                    {
                        var handle = _handles[i].Handle;
                        _handles.RemoveAt(i);
                        handle.Dispose();
                    }
                }
            }

            internal void DisposeWithoutNotify()
            {
                Interlocked.Exchange(ref _session, null);
                DisposeHandles();
            }

            public void Dispose()
            {
                var session = Interlocked.Exchange(ref _session, null);
                if (session is null)
                    return;

                session.ReleaseSuppressScope(this);
                DisposeHandles();
            }

            private void DisposeHandles()
            {
                for (var i = _handles.Count - 1; i >= 0; i--)
                {
                    _handles[i].Handle.Dispose();
                }

                _handles.Clear();
            }
        }
    }
}
