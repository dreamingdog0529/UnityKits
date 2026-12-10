using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Tween.Debug
{
    public static class TweenDebugExtensions
    {
        public static IDisposable BindDebug(
            this TweenRunner runner,
            SignalHost host,
            string sectionName = "tween",
            string controlPrefix = "tween"
        )
        {
            if (runner is null)
            {
                throw new ArgumentNullException(nameof(runner));
            }

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            var controls = new List<ISignalNode>
            {
                SignalNode.Button(
                    $"{controlPrefix}.cancelAll",
                    () => runner.CancelAll(),
                    label: "Cancel All",
                    isEnabled: () => runner.ActiveCount > 0
                ),
                SignalNode.Button(
                    $"{controlPrefix}.completeAll",
                    () => runner.CompleteAll(),
                    label: "Complete All",
                    isEnabled: () => runner.ActiveCount > 0
                ),
            };

            return host.Register(new TweenDebugSection(runner, sectionName), controls);
        }

        private sealed class TweenDebugSection : ISignalSection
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
