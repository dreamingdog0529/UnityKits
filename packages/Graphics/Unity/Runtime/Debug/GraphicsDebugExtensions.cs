using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Graphics.Debug
{
    public static class GraphicsDebugExtensions
    {
        public const int DefaultMaxTargetFrameRate = 240;
        public const string DefaultSectionName = "graphics";
        public const string DefaultControlPrefix = "graphics";

        private const int MinMaxTargetFrameRate = 1;
        private const double IntegerSliderStep = 1.0;

        private static readonly string[] _fullScreenModeNames =
        {
            nameof(DisplayFullScreenMode.ExclusiveFullScreen),
            nameof(DisplayFullScreenMode.FullScreenWindow),
            nameof(DisplayFullScreenMode.MaximizedWindow),
            nameof(DisplayFullScreenMode.Windowed),
        };

        public static IDisposable BindDebug(
            this IGraphicsService graphics,
            SignalHost host,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix,
            int maxTargetFrameRate = DefaultMaxTargetFrameRate
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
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

            if (maxTargetFrameRate < MinMaxTargetFrameRate)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTargetFrameRate),
                    maxTargetFrameRate,
                    "maxTargetFrameRate must be at least 1."
                );
            }

            var controls = new List<ISignalNode>
            {
                SignalNode.Toggle(
                    $"{controlPrefix}.fullScreen",
                    () => graphics.IsFullScreen,
                    v => graphics.SetFullScreen(v),
                    label: "Full Screen"
                ),
                SignalNode.Select(
                    $"{controlPrefix}.fullScreenMode",
                    _fullScreenModeNames,
                    () => FormatFullScreenMode(graphics.FullScreenMode),
                    selected =>
                    {
                        if (TryParseFullScreenMode(selected, out var mode))
                        {
                            graphics.SetFullScreenMode(mode);
                        }
                    },
                    label: "Full Screen Mode"
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.vSync",
                    () => graphics.VSyncEnabled,
                    v => graphics.SetVSyncEnabled(v),
                    label: "VSync"
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.vSyncCount",
                    GraphicsService.MinVSyncCount,
                    GraphicsService.MaxVSyncCount,
                    () => graphics.VSyncCount,
                    v =>
                    {
                        if (
                            TryRoundAndClamp(
                                v,
                                GraphicsService.MinVSyncCount,
                                GraphicsService.MaxVSyncCount,
                                out var count
                            )
                        )
                        {
                            graphics.SetVSyncCount(count);
                        }
                    },
                    step: IntegerSliderStep,
                    label: "VSync Count"
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.targetFrameRate",
                    GraphicsService.UnlimitedFrameRate,
                    maxTargetFrameRate,
                    () => graphics.TargetFrameRate,
                    v =>
                    {
                        if (
                            TryRoundAndClamp(
                                v,
                                GraphicsService.UnlimitedFrameRate,
                                maxTargetFrameRate,
                                out var frameRate
                            )
                        )
                        {
                            graphics.SetTargetFrameRate(frameRate);
                        }
                    },
                    step: IntegerSliderStep,
                    label: "Target Frame Rate"
                ),
                SignalNode.Button($"{controlPrefix}.refresh", () => graphics.Refresh(), label: "Refresh From Display"),
            };

            var qualityNames = graphics.QualityLevelNames;
            if (qualityNames.Count > 0)
            {
                controls.Add(
                    SignalNode.Select(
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
                var resolutionSnapshot = new DisplayResolution[resolutions.Count];
                var resolutionLabels = new string[resolutions.Count];
                for (var i = 0; i < resolutions.Count; i++)
                {
                    resolutionSnapshot[i] = resolutions[i];
                    resolutionLabels[i] = FormatResolutionKey(resolutions[i]);
                }

                var cachedWidth = -1;
                var cachedHeight = -1;
                string? cachedResolutionLabel = null;

                controls.Add(
                    SignalNode.Select(
                        $"{controlPrefix}.resolution",
                        resolutionLabels,
                        () =>
                        {
                            var current = graphics.Resolution;
                            var label = cachedResolutionLabel;
                            if (label is not null && current.Width == cachedWidth && current.Height == cachedHeight)
                            {
                                return label;
                            }

                            label = FormatResolutionKey(current);
                            cachedWidth = current.Width;
                            cachedHeight = current.Height;
                            cachedResolutionLabel = label;
                            return label;
                        },
                        selected =>
                        {
                            for (var i = 0; i < resolutionLabels.Length; i++)
                            {
                                if (string.Equals(resolutionLabels[i], selected, StringComparison.Ordinal))
                                {
                                    graphics.SetResolution(resolutionSnapshot[i]);
                                    return;
                                }
                            }
                        },
                        label: "Resolution"
                    )
                );
            }

            return host.Register(new GraphicsDebugSection(graphics, sectionName), controls);
        }

        private static string FormatFullScreenMode(DisplayFullScreenMode mode)
        {
            var index = (int)mode;
            return (uint)index < (uint)_fullScreenModeNames.Length ? _fullScreenModeNames[index] : mode.ToString();
        }

        private static bool TryParseFullScreenMode(string? selected, out DisplayFullScreenMode mode)
        {
            for (var i = 0; i < _fullScreenModeNames.Length; i++)
            {
                if (string.Equals(_fullScreenModeNames[i], selected, StringComparison.Ordinal))
                {
                    mode = (DisplayFullScreenMode)i;
                    return true;
                }
            }

            mode = default;
            return false;
        }

        private static bool TryRoundAndClamp(double value, int min, int max, out int result)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                result = default;
                return false;
            }

            var clamped = value < min ? min : (value > max ? max : value);
            result = (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
            return true;
        }

        private static string FormatResolutionKey(DisplayResolution resolution) =>
            string.Format(CultureInfo.InvariantCulture, "{0}x{1}", resolution.Width, resolution.Height);

        private sealed class GraphicsDebugSection : ISignalSection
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
                        fullScreenMode = FormatFullScreenMode(_graphics.FullScreenMode),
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
