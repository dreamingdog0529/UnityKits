using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Time.Debug
{
    public static class TimeDebugExtensions
    {
        public const double DefaultMaxScale = 4.0;
        public const double DefaultScaleStep = 0.05;
        public const float DefaultStepFrameDeltaTime = 1f / 60f;

        public static IDisposable BindDebug<TChannels>(
            this Time<TChannels> time,
            DebugHub hub,
            string sectionName = "time",
            string controlPrefix = "time",
            double maxScale = DefaultMaxScale,
            double scaleStep = DefaultScaleStep,
            float stepFrameDeltaTime = DefaultStepFrameDeltaTime
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (time is null)
                throw new ArgumentNullException(nameof(time));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            if (!(stepFrameDeltaTime >= 0f && stepFrameDeltaTime < float.PositiveInfinity))
                throw new ArgumentOutOfRangeException(
                    nameof(stepFrameDeltaTime),
                    stepFrameDeltaTime,
                    "Step frame delta time must be a non-negative finite number."
                );

            var controls = new List<DebugControl>
            {
                new DebugButton(
                    $"{controlPrefix}.pauseAll",
                    () => time.PauseAll(),
                    label: "Pause All",
                    isInteractable: () => !time.IsGloballyPaused
                ),
                new DebugButton(
                    $"{controlPrefix}.resumeAll",
                    () => time.ResumeAll(),
                    label: "Resume All",
                    isInteractable: () => time.IsGloballyPaused
                ),
                new DebugButton(
                    $"{controlPrefix}.stepFrame",
                    () => time.StepFrame(stepFrameDeltaTime),
                    label: "Step Frame"
                ),
                new DebugButton($"{controlPrefix}.resetAll", () => time.ResetAll(), label: "Reset All"),
            };

            var channels = time.AllChannels;
            for (var i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                var idBase = $"{controlPrefix}.{channel.Path}";
                controls.Add(
                    new DebugToggle(
                        $"{idBase}.paused",
                        () => channel.IsPaused,
                        v => channel.IsPaused = v,
                        label: $"{channel.Path} Paused"
                    )
                );
                controls.Add(
                    new DebugSlider(
                        $"{idBase}.scale",
                        0.0,
                        maxScale,
                        () => channel.Scale,
                        v => channel.Scale = (float)v,
                        step: scaleStep,
                        label: $"{channel.Path} Scale"
                    )
                );
            }

            return hub.Register(new TimeDebugSection<TChannels>(time, sectionName), controls);
        }

        private sealed class TimeDebugSection<TChannels> : IDebugSection
            where TChannels : class, ITimeChannelSet, new()
        {
            private readonly Time<TChannels> _time;

            public TimeDebugSection(Time<TChannels> time, string name)
            {
                _time = time;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var all = _time.AllChannels;
                var channelDtos = new object[all.Count];
                for (var i = 0; i < all.Count; i++)
                {
                    var ch = all[i];
                    channelDtos[i] = new
                    {
                        name = ch.Name,
                        path = ch.Path,
                        parentPath = ch.Parent?.Path,
                        scale = ch.Scale,
                        effectiveScale = ch.EffectiveScale,
                        isPaused = ch.IsPaused,
                        isEffectivelyPaused = ch.IsEffectivelyPaused,
                        deltaTime = ch.DeltaTime,
                        elapsedTime = ch.ElapsedTime,
                    };
                }

                return JsonSerializer.SerializeToElement(
                    new { isGloballyPaused = _time.IsGloballyPaused, channels = channelDtos }
                );
            }
        }
    }
}
