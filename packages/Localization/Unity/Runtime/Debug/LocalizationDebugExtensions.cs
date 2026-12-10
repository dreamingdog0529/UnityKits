using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Localization.Debug
{
    public static class LocalizationDebugExtensions
    {
        public static IDisposable BindDebug(
            this LocalizationService service,
            SignalHost host,
            string sectionName = "localization",
            string controlPrefix = "localization"
        )
        {
            if (service is null)
            {
                throw new ArgumentNullException(nameof(service));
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

            var localeOptions = BuildLocaleOptions(service);
            var switchController = new LocaleSwitchController(service);
            var controls = new List<ISignalNode>(3)
            {
                SignalNode.Select(
                    $"{controlPrefix}.locale",
                    localeOptions,
                    () => service.CurrentLocale.Value,
                    switchController.RequestSwitch,
                    label: "Locale",
                    isEnabled: () => switchController.IsAvailable
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.pseudoLocalization",
                    () => service.IsPseudoLocalizationEnabled,
                    enabled => service.IsPseudoLocalizationEnabled = enabled,
                    label: "Pseudo-Localization"
                ),
                SignalNode.Button(
                    $"{controlPrefix}.clearMissingKeys",
                    service.ClearRecordedMissingKeys,
                    label: "Clear Missing Keys"
                ),
            };

            var registration = host.Register(new LocalizationDebugSection(service, sectionName), controls);
            return new DebugBinding(registration, switchController);
        }

        private static List<string> BuildLocaleOptions(LocalizationService service)
        {
            var supported = service.SupportedLocales;
            var options = new List<string>(supported.Count + 1);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < supported.Count; i++)
            {
                var value = supported[i].Value;
                if (!string.IsNullOrWhiteSpace(value) && seen.Add(value))
                {
                    options.Add(value);
                }
            }

            var current = service.CurrentLocale.Value;
            if (!string.IsNullOrWhiteSpace(current) && seen.Add(current))
            {
                options.Add(current);
            }

            return options;
        }

        private sealed class DebugBinding : IDisposable
        {
            private readonly IDisposable _registration;
            private readonly LocaleSwitchController _switchController;
            private int _disposed;

            public DebugBinding(IDisposable registration, LocaleSwitchController switchController)
            {
                _registration = registration;
                _switchController = switchController;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _switchController.Dispose();
                _registration.Dispose();
            }
        }

        private sealed class LocaleSwitchController : IDisposable
        {
            private readonly LocalizationService _service;
            private readonly CancellationTokenSource _cts = new();
            private int _switching;
            private int _disposed;

            public LocaleSwitchController(LocalizationService service)
            {
                _service = service;
            }

            public bool IsAvailable => Volatile.Read(ref _switching) == 0 && Volatile.Read(ref _disposed) == 0;

            public void RequestSwitch(string localeValue)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                if (!LocaleCode.TryParse(localeValue, out var targetLocale) || _service.CurrentLocale == targetLocale)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref _switching, 1, 0) != 0)
                {
                    return;
                }

                _ = SwitchAsync(targetLocale);
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _cts.Cancel();
                _cts.Dispose();
            }

            private async Task SwitchAsync(LocaleCode targetLocale)
            {
                try
                {
                    await _service.SetLocaleAsync(targetLocale, _cts.Token);
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    global::UnityEngine.Debug.LogError(
                        $"[UnityKits.Localization.Debug] Failed to switch locale to '{targetLocale}': {ex}"
                    );
                }
                finally
                {
                    Interlocked.Exchange(ref _switching, 0);
                }
            }
        }

        private sealed class LocalizationDebugSection : ISignalSection
        {
            private readonly LocalizationService _service;

            public LocalizationDebugSection(LocalizationService service, string name)
            {
                _service = service;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var supported = _service.SupportedLocales;
                var loadedTables = _service.GetLoadedTableIds();
                var recordedMissing = _service.RecordedMissingKeys;
                var missingKeys = new List<string>(recordedMissing.Count);
                foreach (var key in recordedMissing)
                {
                    missingKeys.Add(key.ToString());
                }

                missingKeys.Sort(StringComparer.Ordinal);
                _service.TryGetFont(out var resolvedFont);

                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteString("currentLocale", _service.CurrentLocale.Value);

                    writer.WriteStartArray("supportedLocales");
                    for (var i = 0; i < supported.Count; i++)
                    {
                        writer.WriteStringValue(supported[i].Value);
                    }

                    writer.WriteEndArray();

                    writer.WriteBoolean("pseudoLocalization", _service.IsPseudoLocalizationEnabled);

                    writer.WriteStartArray("loadedTables");
                    for (var i = 0; i < loadedTables.Count; i++)
                    {
                        writer.WriteStringValue(loadedTables[i]);
                    }

                    writer.WriteEndArray();

                    writer.WriteStartArray("missingKeys");
                    for (var i = 0; i < missingKeys.Count; i++)
                    {
                        writer.WriteStringValue(missingKeys[i]);
                    }

                    writer.WriteEndArray();

                    writer.WriteStartObject("resolvedFont");
                    writer.WriteString("matchedLocale", resolvedFont.MatchedLocale.Value);
                    if (resolvedFont.FontAsset != null)
                    {
                        writer.WriteString("fontAssetName", resolvedFont.FontAsset.name);
                    }
                    else
                    {
                        writer.WriteNull("fontAssetName");
                    }

                    if (resolvedFont.Font != null)
                    {
                        writer.WriteString("fontName", resolvedFont.Font.name);
                    }
                    else
                    {
                        writer.WriteNull("fontName");
                    }

                    writer.WriteNumber("fallbackCount", resolvedFont.FallbackFontAssets.Count);
                    writer.WriteEndObject();

                    writer.WriteEndObject();
                }

                using var document = JsonDocument.Parse(stream.ToArray());
                return document.RootElement.Clone();
            }
        }
    }
}
