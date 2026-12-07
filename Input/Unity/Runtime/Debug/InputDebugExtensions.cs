using System;
using System.Text.Json;
using System.Threading;
using UnityEngine.InputSystem;
using UnityKits.Debug;

namespace UnityKits.Input.Debug
{
    public static class InputDebugExtensions
    {
        public static IDisposable BindDebug(
            this InputService input,
            DebugHub hub,
            string sectionName = "input",
            string controlPrefix = "input"
        )
        {
            if (input is null)
                throw new ArgumentNullException(nameof(input));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("セクション名が空または空白のみです。", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException(
                    "コントロールプレフィックスが空または空白のみです。",
                    nameof(controlPrefix)
                );

            var suppressHolder = new DebugSuppressHolder(input);
            var registration = hub.Register(
                new InputDebugSection(input, sectionName),
                new DebugToggle(
                    $"{controlPrefix}.suppressed",
                    () => input.IsSuppressed,
                    value => suppressHolder.SetSuppressed(value),
                    label: "Suppressed"
                ),
                new DebugButton(
                    $"{controlPrefix}.resetBindings",
                    () =>
                    {
                        if (!input.IsDisposed && !input.Bindings.IsRebinding)
                            input.Bindings.ResetAll();
                    },
                    label: "Reset Bindings",
                    isInteractable: () => !input.IsDisposed && !input.Bindings.IsRebinding
                )
            );

            return new CombinedDisposable(registration, suppressHolder);
        }

        private sealed class DebugSuppressHolder : IDisposable
        {
            private readonly InputService _input;
            private IDisposable? _scope;

            public DebugSuppressHolder(InputService input)
            {
                _input = input;
            }

            public void SetSuppressed(bool suppressed)
            {
                if (_input.IsDisposed)
                    return;

                if (suppressed)
                {
                    _scope ??= _input.Suppress();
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

            public CombinedDisposable(IDisposable first, IDisposable second)
            {
                _first = first;
                _second = second;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _first, null)?.Dispose();
                Interlocked.Exchange(ref _second, null)?.Dispose();
            }
        }

        private sealed class InputDebugSection : IDebugSection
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
                if (_input.IsDisposed)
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
                foreach (var action in _input.Asset)
                {
                    var bindings = action.bindings;
                    for (var i = 0; i < bindings.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(bindings[i].overridePath))
                            overrideCount++;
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
