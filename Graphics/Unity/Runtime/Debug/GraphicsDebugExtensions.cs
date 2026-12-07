using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Graphics.Debug
{
    public static class GraphicsDebugExtensions
    {
        private static readonly string[] _fullScreenModeNames =
        {
            nameof(DisplayFullScreenMode.ExclusiveFullScreen),
            nameof(DisplayFullScreenMode.FullScreenWindow),
            nameof(DisplayFullScreenMode.MaximizedWindow),
            nameof(DisplayFullScreenMode.Windowed),
        };

        public static IDisposable BindDebug(
            this IGraphicsService graphics,
            DebugHub hub,
            string sectionName = "graphics",
            string controlPrefix = "graphics",
            int maxTargetFrameRate = 240
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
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

            if (maxTargetFrameRate < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTargetFrameRate),
                    maxTargetFrameRate,
                    "maxTargetFrameRate must be at least 1."
                );
            }

            var controls = new List<DebugControl>
            {
                new DebugToggle(
                    $"{controlPrefix}.fullScreen",
                    () => graphics.IsFullScreen,
                    v => graphics.SetFullScreen(v),
                    label: "Full Screen"
                ),
                new DebugSelect(
                    $"{controlPrefix}.fullScreenMode",
                    _fullScreenModeNames,
                    () => graphics.FullScreenMode.ToString(),
                    selected =>
                    {
                        if (Enum.TryParse<DisplayFullScreenMode>(selected, ignoreCase: false, out var mode))
                        {
                            graphics.SetFullScreenMode(mode);
                        }
                    },
                    label: "Full Screen Mode"
                ),
                new DebugToggle(
                    $"{controlPrefix}.vSync",
                    () => graphics.VSyncEnabled,
                    v => graphics.SetVSyncEnabled(v),
                    label: "VSync"
                ),
                new DebugSlider(
                    $"{controlPrefix}.vSyncCount",
                    GraphicsService.MinVSyncCount,
                    GraphicsService.MaxVSyncCount,
                    () => graphics.VSyncCount,
                    v => graphics.SetVSyncCount((int)Math.Round(v, MidpointRounding.AwayFromZero)),
                    step: 1,
                    label: "VSync Count"
                ),
                new DebugSlider(
                    $"{controlPrefix}.targetFrameRate",
                    GraphicsService.UnlimitedFrameRate,
                    maxTargetFrameRate,
                    () => graphics.TargetFrameRate,
                    v => graphics.SetTargetFrameRate((int)Math.Round(v, MidpointRounding.AwayFromZero)),
                    step: 1,
                    label: "Target Frame Rate"
                ),
                new DebugButton($"{controlPrefix}.refresh", () => graphics.Refresh(), label: "Refresh From Display"),
            };

            var qualityNames = graphics.QualityLevelNames;
            if (qualityNames.Count > 0)
            {
                controls.Add(
                    new DebugSelect(
                        $"{controlPrefix}.qualityLevel",
                        qualityNames,
                        () => graphics.QualityLevelName ?? qualityNames[0],
                        selected => graphics.TrySetQualityLevel(selected),
                        label: "Quality Level"
                    )
                );
            }

            var resolutions = graphics.AvailableResolutions;
            if (resolutions.Count > 0)
            {
                var resolutionLabels = new string[resolutions.Count];
                for (var i = 0; i < resolutions.Count; i++)
                {
                    resolutionLabels[i] = FormatResolutionKey(resolutions[i]);
                }

                controls.Add(
                    new DebugSelect(
                        $"{controlPrefix}.resolution",
                        resolutionLabels,
                        () => FormatResolutionKey(graphics.Resolution),
                        selected =>
                        {
                            var available = graphics.AvailableResolutions;
                            for (var i = 0; i < available.Count; i++)
                            {
                                if (
                                    string.Equals(FormatResolutionKey(available[i]), selected, StringComparison.Ordinal)
                                )
                                {
                                    graphics.SetResolution(available[i]);
                                    return;
                                }
                            }
                        },
                        label: "Resolution"
                    )
                );
            }

            return hub.Register(new GraphicsDebugSection(graphics, sectionName), controls);
        }

        private static string FormatResolutionKey(DisplayResolution resolution) =>
            string.Format(CultureInfo.InvariantCulture, "{0}x{1}", resolution.Width, resolution.Height);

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
                    resDtos[i] = new
                    {
                        width = r.Width,
                        height = r.Height,
                        refreshRateHz = r.RefreshRate.IsSpecified ? r.RefreshRate.Value : (double?)null,
                    };
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        width = _graphics.ResolutionWidth,
                        height = _graphics.ResolutionHeight,
                        refreshRateHz = _graphics.Resolution.RefreshRate.IsSpecified
                            ? _graphics.Resolution.RefreshRate.Value
                            : (double?)null,
                        fullScreenMode = _graphics.FullScreenMode.ToString(),
                        isFullScreen = _graphics.IsFullScreen,
                        qualityLevel = _graphics.QualityLevel,
                        qualityLevelName = _graphics.QualityLevelName,
                        vSyncCount = _graphics.VSyncCount,
                        vSyncEnabled = _graphics.VSyncEnabled,
                        targetFrameRate = _graphics.TargetFrameRate,
                        availableQualityLevels = _graphics.QualityLevelNames,
                        availableResolutions = resDtos,
                    }
                );
            }
        }
    }
}
