using System;
using System.Text.Json;
using System.Threading;
using UnityKits.Debug.Signals;

namespace UnityKits.Input.Debug
{
    public static class InputDebugExtensions
    {
        public const string DefaultSectionName = "input";
        public const string DefaultSessionSectionName = "inputSession";

        public static IDisposable BindDebug(
            this InputService input,
            SignalHost host,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultSectionName
        )
        {
            if (input is null)
                throw new ArgumentNullException(nameof(input));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("セクション名が空または空白のみです。", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException(
                    "コントロールプレフィックスが空または空白のみです。",
                    nameof(controlPrefix)
                );

            var suppressHolder = new DebugSuppressHolder(input);
            var registration = host.Register(
                new InputDebugSection(input, sectionName),
                SignalNode.Toggle(
                    $"{controlPrefix}.suppressed",
                    () => suppressHolder.IsSuppressed,
                    value => suppressHolder.SetSuppressed(value),
                    label: "Suppressed",
                    isEnabled: () => !input.IsDisposed
                ),
                SignalNode.Button(
                    $"{controlPrefix}.resetBindings",
                    () =>
                    {
                        if (!input.IsDisposed && !input.Bindings.IsRebinding)
                            input.Bindings.ResetAll();
                    },
                    label: "Reset Bindings",
                    isEnabled: () => !input.IsDisposed && !input.Bindings.IsRebinding
                )
            );

            Action onDisposing = suppressHolder.Dispose;
            if (!input.IsDisposed)
                input.Disposing += onDisposing;

            return new CombinedDisposable(registration, suppressHolder, input, onDisposing);
        }

        public static IDisposable BindDebug(
            this InputSession session,
            SignalHost host,
            string sectionName = DefaultSessionSectionName,
            string controlPrefix = DefaultSessionSectionName
        )
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("セクション名が空または空白のみです。", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException(
                    "コントロールプレフィックスが空または空白のみです。",
                    nameof(controlPrefix)
                );

            var suppressHolder = new DebugSessionSuppressHolder(session);
            var registration = host.Register(
                new InputSessionDebugSection(session, sectionName),
                SignalNode.Toggle(
                    $"{controlPrefix}.suppressed",
                    () => suppressHolder.IsSuppressed,
                    value => suppressHolder.SetSuppressed(value),
                    label: "Suppress All Players",
                    isEnabled: () => !session.IsDisposed
                )
            );

            Action onDisposing = suppressHolder.Dispose;
            if (!session.IsDisposed)
                session.Disposing += onDisposing;

            return new SessionCombinedDisposable(registration, suppressHolder, session, onDisposing);
        }

        private sealed class DebugSuppressHolder : IDisposable
        {
            private readonly InputService _input;
            private IDisposable? _scope;

            public DebugSuppressHolder(InputService input)
            {
                _input = input;
            }

            public bool IsSuppressed => Volatile.Read(ref _scope) is not null;

            public void SetSuppressed(bool suppressed)
            {
                if (_input.IsDisposed)
                    return;

                if (suppressed)
                {
                    if (Volatile.Read(ref _scope) is null)
                    {
                        var scope = _input.Suppress();
                        if (Interlocked.CompareExchange(ref _scope, scope, null) is not null)
                            scope.Dispose();
                    }
                }
                else
                {
                    var scope = Interlocked.Exchange(ref _scope, null);
                    scope?.Dispose();
                }
            }

            public void Dispose()
            {
                var scope = Interlocked.Exchange(ref _scope, null);
                scope?.Dispose();
            }
        }

        private sealed class DebugSessionSuppressHolder : IDisposable
        {
            private readonly InputSession _session;
            private IDisposable? _scope;

            public DebugSessionSuppressHolder(InputSession session)
            {
                _session = session;
            }

            public bool IsSuppressed => Volatile.Read(ref _scope) is not null;

            public void SetSuppressed(bool suppressed)
            {
                if (_session.IsDisposed)
                    return;

                if (suppressed)
                {
                    if (Volatile.Read(ref _scope) is null)
                    {
                        var scope = _session.SuppressAll();
                        if (Interlocked.CompareExchange(ref _scope, scope, null) is not null)
                            scope.Dispose();
                    }
                }
                else
                {
                    var scope = Interlocked.Exchange(ref _scope, null);
                    scope?.Dispose();
                }
            }

            public void Dispose()
            {
                var scope = Interlocked.Exchange(ref _scope, null);
                scope?.Dispose();
            }
        }

        private sealed class CombinedDisposable : IDisposable
        {
            private IDisposable? _first;
            private IDisposable? _second;
            private InputService? _input;
            private Action? _onDisposing;

            public CombinedDisposable(IDisposable first, IDisposable second, InputService input, Action onDisposing)
            {
                _first = first;
                _second = second;
                _input = input;
                _onDisposing = onDisposing;
            }

            public void Dispose()
            {
                var input = Interlocked.Exchange(ref _input, null);
                var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                if (input is not null && onDisposing is not null)
                    input.Disposing -= onDisposing;

                try
                {
                    Interlocked.Exchange(ref _first, null)?.Dispose();
                }
                finally
                {
                    Interlocked.Exchange(ref _second, null)?.Dispose();
                }
            }
        }

        private sealed class SessionCombinedDisposable : IDisposable
        {
            private IDisposable? _first;
            private IDisposable? _second;
            private InputSession? _session;
            private Action? _onDisposing;

            public SessionCombinedDisposable(
                IDisposable first,
                IDisposable second,
                InputSession session,
                Action onDisposing
            )
            {
                _first = first;
                _second = second;
                _session = session;
                _onDisposing = onDisposing;
            }

            public void Dispose()
            {
                var session = Interlocked.Exchange(ref _session, null);
                var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                if (session is not null && onDisposing is not null)
                    session.Disposing -= onDisposing;

                try
                {
                    Interlocked.Exchange(ref _first, null)?.Dispose();
                }
                finally
                {
                    Interlocked.Exchange(ref _second, null)?.Dispose();
                }
            }
        }

        private sealed class InputDebugSection : ISignalSection
        {
            private readonly InputService _input;

            public InputDebugSection(InputService input, string name)
            {
                _input = input;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                if (_input.IsDisposed || _input.Asset == null)
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            disposed = true,
                            activeMaps = Array.Empty<string>(),
                            isSuppressed = false,
                            isRebinding = false,
                            overrideCount = 0,
                            deviceMode = string.Empty,
                            activeDeviceFamily = InputDeviceFamily.Unknown.ToString(),
                            activeControlScheme = string.Empty,
                            hasLostDevice = false,
                            hasUnsavedAdjustments = false,
                        }
                    );
                }

                var active = _input.ActiveMaps;
                var mapNames = new string[active.Count];
                for (var i = 0; i < active.Count; i++)
                {
                    mapNames[i] = active[i].name;
                }

                var overrideCount = 0;
                var maps = _input.Asset.actionMaps;
                for (var m = 0; m < maps.Count; m++)
                {
                    var actions = maps[m].actions;
                    for (var a = 0; a < actions.Count; a++)
                    {
                        var bindings = actions[a].bindings;
                        for (var b = 0; b < bindings.Count; b++)
                        {
                            if (!string.IsNullOrEmpty(bindings[b].overridePath))
                                overrideCount++;
                        }
                    }
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        disposed = false,
                        activeMaps = mapNames,
                        isSuppressed = _input.IsSuppressed,
                        isRebinding = _input.Bindings.IsRebinding,
                        overrideCount,
                        deviceMode = _input.Devices.Mode.ToString(),
                        activeDeviceFamily = _input.Devices.ActiveDeviceFamily.ToString(),
                        activeControlScheme = _input.Devices.ActiveControlScheme ?? string.Empty,
                        hasLostDevice = _input.Devices.HasLostDevice,
                        hasUnsavedAdjustments = _input.Adjustments.HasUnsavedChanges,
                    }
                );
            }
        }

        private sealed class InputSessionDebugSection : ISignalSection
        {
            private readonly InputSession _session;

            public InputSessionDebugSection(InputSession session, string name)
            {
                _session = session;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                if (_session.IsDisposed)
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            disposed = true,
                            maxPlayers = 0,
                            playerCount = 0,
                            isJoiningEnabled = false,
                            players = Array.Empty<object>(),
                        }
                    );
                }

                var players = _session.Players;
                var playerSnapshots = new object[players.Count];
                for (var i = 0; i < players.Count; i++)
                {
                    var player = players[i];
                    var service = player.Input;
                    playerSnapshots[i] = new
                    {
                        playerIndex = player.PlayerIndex,
                        isDeviceLost = player.IsDeviceLost,
                        deviceMode = service.Devices.Mode.ToString(),
                        activeDeviceFamily = service.Devices.ActiveDeviceFamily.ToString(),
                        activeControlScheme = service.Devices.ActiveControlScheme ?? string.Empty,
                        assignedDeviceCount = service.Devices.AssignedDevices.Count,
                        isSuppressed = service.IsSuppressed,
                        isRebinding = service.Bindings.IsRebinding,
                    };
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        disposed = false,
                        maxPlayers = _session.MaxPlayers,
                        playerCount = _session.PlayerCount,
                        isJoiningEnabled = _session.IsJoiningEnabled,
                        players = playerSnapshots,
                    }
                );
            }
        }
    }
}
