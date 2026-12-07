using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.LitMotionExtensions.Debug
{
    /// <summary>
    /// <see cref="IMotionSlotRegistryDiagnostics"/> を <see cref="DebugHub"/> へ接続する拡張メソッド群。
    /// </summary>
    public static class MotionRegistryDebugExtensions
    {
        /// <summary>
        /// レジストリのライブ統計スナップショットと一括操作（Sweep / Cancel All / Complete All）を
        /// <see cref="DebugHub"/> へ登録する。
        /// </summary>
        public static IDisposable BindDebug(
            this IMotionSlotRegistryDiagnostics registry,
            DebugHub hub,
            string sectionName = "litmotion",
            string controlPrefix = "litmotion"
        )
        {
            if (registry is null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            var controls = new List<DebugControl>
            {
                new DebugButton($"{controlPrefix}.sweep", () => registry.Sweep(), label: "Sweep Inactive"),
                new DebugButton(
                    $"{controlPrefix}.cancelAll",
                    () => registry.CancelAll(),
                    label: "Cancel All",
                    isInteractable: () => registry.ActiveEntryCount > 0
                ),
                new DebugButton(
                    $"{controlPrefix}.completeAll",
                    () => registry.CompleteAll(),
                    label: "Complete All",
                    isInteractable: () => registry.ActiveEntryCount > 0
                ),
            };

            return hub.Register(new MotionRegistryDebugSection(registry, sectionName), controls);
        }

        private sealed class MotionRegistryDebugSection : IDebugSection
        {
            private readonly IMotionSlotRegistryDiagnostics _registry;

            public MotionRegistryDebugSection(IMotionSlotRegistryDiagnostics registry, string name)
            {
                _registry = registry;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        entryCount = _registry.EntryCount,
                        activeEntryCount = _registry.ActiveEntryCount,
                        sweepThreshold = _registry.SweepThreshold,
                        maxReentrancyDepth = _registry.MaxReentrancyDepth,
                        totalRegisteredCount = _registry.TotalRegisteredCount,
                        totalReplacedCount = _registry.TotalReplacedCount,
                        totalCanceledCount = _registry.TotalCanceledCount,
                        totalCompletedCount = _registry.TotalCompletedCount,
                    }
                );
            }
        }
    }
}
