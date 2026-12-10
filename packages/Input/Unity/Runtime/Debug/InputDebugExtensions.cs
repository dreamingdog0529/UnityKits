using System;
using System.Text.Json;
using System.Threading;
using UnityKits.Debug.Signals;

namespace UnityKits.Input.Debug
{
    public static class InputDebugExtensions
    {
        public const string DefaultSectionName = "input";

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
                    }
                );
            }
        }
    }
}
