using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Graphics.Debug
{
    public static class GraphicsDebugExtensions
    {
        public static IDisposable BindDebug(this IGraphicsService graphics, DebugHub hub, string sectionName = "graphics", string controlPrefix = "graphics", int maxTargetFrameRate = 240)
        {
            if (graphics is null)
                throw new ArgumentNullException(nameof(graphics));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            if (maxTargetFrameRate < 1)
                throw new ArgumentOutOfRangeException(nameof(maxTargetFrameRate), maxTargetFrameRate, "maxTargetFrameRate must be at least 1.");

            var controls = new List<DebugControl> { new DebugToggle($"{controlPrefix}.fullScreen", () => graphics.IsFullScreen.CurrentValue, graphics.SetFullScreen, label: "Full Screen"), new DebugToggle($"{controlPrefix}.vSync", () => graphics.VSyncEnabled.CurrentValue, graphics.SetVSyncEnabled, label: "VSync"), new DebugSlider($"{controlPrefix}.targetFrameRate", -1, maxTargetFrameRate, () => graphics.TargetFrameRate.CurrentValue, v => graphics.SetTargetFrameRate((int)Math.Round(v, MidpointRounding.AwayFromZero)), step: 1, label: "Target Frame Rate") };

            var qualityNames = graphics.QualityLevelNames;
            if (qualityNames.Count > 0)
            {
                controls.Add(
                    new DebugSelect(
                        $"{controlPrefix}.qualityLevel",
                        qualityNames,
                        () =>
                        {
                            var idx = graphics.QualityLevel.CurrentValue;
                            return idx >= 0 && idx < qualityNames.Count ? qualityNames[idx] : qualityNames[0];
                        },
                        selected =>
                        {
                            for (var i = 0; i < qualityNames.Count; i++)
                            {
                                if (string.Equals(qualityNames[i], selected, StringComparison.Ordinal))
                                {
                                    graphics.SetQualityLevel(i);
                                    return;
                                }
                            }
                        },
                        label: "Quality Level"
                    )
                );
            }

            return hub.Register(new GraphicsDebugSection(graphics, sectionName), controls);
        }

        private sealed class GraphicsDebugSection : IDebugSection
        {
            private readonly IGraphicsService _graphics;

            public GraphicsDebugSection(IGraphicsService graphics, string name)
            {
                _graphics = graphics;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var resolutions = _graphics.AvailableResolutions;
                var resDtos = new object[resolutions.Count];
                for (var i = 0; i < resolutions.Count; i++)
                {
                    var r = resolutions[i];
                    resDtos[i] = new { width = r.width, height = r.height };
                }

                var qualityIndex = _graphics.QualityLevel.CurrentValue;
                var qualityNames = _graphics.QualityLevelNames;
                var qualityName = qualityIndex >= 0 && qualityIndex < qualityNames.Count ? qualityNames[qualityIndex] : null;

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        width = _graphics.ResolutionWidth.CurrentValue,
                        height = _graphics.ResolutionHeight.CurrentValue,
                        isFullScreen = _graphics.IsFullScreen.CurrentValue,
                        qualityLevel = qualityIndex,
                        qualityLevelName = qualityName,
                        vSyncEnabled = _graphics.VSyncEnabled.CurrentValue,
                        targetFrameRate = _graphics.TargetFrameRate.CurrentValue,
                        availableQualityLevels = qualityNames,
                        availableResolutions = resDtos,
                    }
                );
            }
        }
    }
}
