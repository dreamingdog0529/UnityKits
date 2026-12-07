using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Lifecycle.Debug
{
    public static class LifecycleDebugExtensions
    {
        public static IDisposable BindDebug(
            this IAppLifecycle lifecycle,
            DebugHub hub,
            string sectionName = "lifecycle",
            string controlPrefix = "lifecycle"
        )
        {
            if (lifecycle is null)
                throw new ArgumentNullException(nameof(lifecycle));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var controls = new List<DebugControl>();
            if (lifecycle is AppLifecycle mutable)
            {
                controls.Add(
                    new DebugToggle(
                        $"{controlPrefix}.paused",
                        () => mutable.IsPaused,
                        v => mutable.SetPaused(v),
                        label: "Paused"
                    )
                );
                controls.Add(
                    new DebugToggle(
                        $"{controlPrefix}.focused",
                        () => mutable.IsFocused,
                        v => mutable.SetFocused(v),
                        label: "Focused"
                    )
                );
                controls.Add(
                    new DebugButton(
                        $"{controlPrefix}.lowMemory",
                        () => mutable.NotifyLowMemory(),
                        label: "Notify Low Memory",
                        isInteractable: () => !mutable.IsQuitting
                    )
                );
                controls.Add(
                    new DebugButton(
                        $"{controlPrefix}.quit",
                        () => mutable.NotifyQuitting(),
                        label: "Notify Quitting",
                        isInteractable: () => !mutable.IsQuitting
                    )
                );
            }

            return hub.Register(new LifecycleDebugSection(lifecycle, sectionName), controls);
        }

        private sealed class LifecycleDebugSection : IDebugSection
        {
            private readonly IAppLifecycle _lifecycle;

            public LifecycleDebugSection(IAppLifecycle lifecycle, string name)
            {
                _lifecycle = lifecycle;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() =>
                JsonSerializer.SerializeToElement(
                    new
                    {
                        isPaused = _lifecycle.IsPaused,
                        isFocused = _lifecycle.IsFocused,
                        isQuitting = _lifecycle.IsQuitting,
                        isActive = _lifecycle.IsActive,
                    }
                );
        }
    }
}
