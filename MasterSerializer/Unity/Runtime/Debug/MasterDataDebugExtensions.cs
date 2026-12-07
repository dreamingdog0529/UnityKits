using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.Debug;

namespace UnityKits.MasterSerializer.Debug
{
    public static class MasterDataDebugExtensions
    {
        public static IDisposable BindDebug(
            this IMasterDataProvider provider,
            DebugHub hub,
            string sectionName = "masterData",
            string controlPrefix = "masterData"
        )
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            if (hub == null)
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
                    $"{controlPrefix}.reload",
                    () => _ = ReloadSafelyAsync(provider),
                    label: "Reload Master Data"
                ),
                new DebugButton($"{controlPrefix}.unload", () => provider.Unload(), label: "Unload Master Data"),
            };

            return hub.Register(new MasterDataDebugSection(provider, sectionName), controls);
        }

        private static async Task ReloadSafelyAsync(IMasterDataProvider provider)
        {
            try
            {
                await provider.ReloadUntypedAsync().ConfigureAwait(false);
            }
            catch
            {
                // LastError に記録されるため、デバッグボタンからの fire-and-forget では握りつぶす。
            }
        }

        private sealed class MasterDataDebugSection : IDebugSection
        {
            private readonly IMasterDataProvider _provider;

            public MasterDataDebugSection(IMasterDataProvider provider, string name)
            {
                _provider = provider;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        key = _provider.Key,
                        isLoaded = _provider.IsLoaded,
                        lastByteCount = _provider.LastByteCount,
                        loadCount = _provider.LoadCount,
                        lastLoadedAtUtc = _provider.LastLoadedAtUtc?.ToString("O"),
                        lastError = _provider.LastError?.Message,
                    }
                );
            }
        }
    }
}
