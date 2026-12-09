using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Tween.Debug
{
    public static class TweenDebugExtensions
    {
        public static IDisposable BindDebug(
            this TweenRunner runner,
            DebugHub hub,
            string sectionName = "tween",
            string controlPrefix = "tween"
        )
        {
            if (runner is null)
            {
                throw new ArgumentNullException(nameof(runner));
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
                new DebugButton(
                    $"{controlPrefix}.cancelAll",
                    () => runner.CancelAll(),
                    label: "Cancel All",
                    isInteractable: () => runner.ActiveCount > 0
                ),
                new DebugButton(
                    $"{controlPrefix}.completeAll",
                    () => runner.CompleteAll(),
                    label: "Complete All",
                    isInteractable: () => runner.ActiveCount > 0
                ),
            };

            return hub.Register(new TweenDebugSection(runner, sectionName), controls);
        }

        private sealed class TweenDebugSection : IDebugSection
        {
            private readonly TweenRunner _runner;

            public TweenDebugSection(TweenRunner runner, string name)
            {
                _runner = runner;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var snapshot = new
                {
                    activeCount = _runner.ActiveCount,
                    peakActiveCount = _runner.PeakActiveCount,
                    capacity = _runner.Capacity,
                    totalStartedCount = _runner.TotalStartedCount,
                    totalCompletedCount = _runner.TotalCompletedCount,
                    totalCanceledCount = _runner.TotalCanceledCount,
                    totalReplacedCount = _runner.TotalReplacedCount,
                    byType = new
                    {
                        delay = _runner.DelayActiveCount,
                        @float = _runner.FloatActiveCount,
                        @double = _runner.DoubleActiveCount,
                        @int = _runner.IntActiveCount,
                        sequence = _runner.SequenceActiveCount,
                        vector2 = _runner.Vector2ActiveCount,
                        vector3 = _runner.Vector3ActiveCount,
                        vector4 = _runner.Vector4ActiveCount,
                        quaternion = _runner.QuaternionActiveCount,
                        color = _runner.ColorActiveCount,
                        rect = _runner.RectActiveCount,
                    },
                };

                return JsonSerializer.SerializeToElement(snapshot);
            }
        }
    }
}
