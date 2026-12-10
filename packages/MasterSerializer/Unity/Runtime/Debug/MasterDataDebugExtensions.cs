using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.MasterSerializer.Debug
{
    public static class MasterDataDebugExtensions
    {
        public static IDisposable BindDebug(
            this IMasterDataProvider provider,
            SignalHost host,
            string sectionName = "masterData",
            string controlPrefix = "masterData"
        )
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            if (host == null)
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
                    $"{controlPrefix}.reload",
                    () => _ = ReloadSafelyAsync(provider),
                    label: "Reload Master Data"
                ),
                SignalNode.Button($"{controlPrefix}.unload", () => UnloadSafely(provider), label: "Unload Master Data"),
            };

            return host.Register(new MasterDataDebugSection(provider, sectionName), controls);
        }

        private static void UnloadSafely(IMasterDataProvider provider)
        {
            try
            {
                provider.Unload();
            }
            catch (ObjectDisposedException)
            {
                // 破棄済みプロバイダに対するデバッグボタン操作では例外を握りつぶす。
            }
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

        private sealed class MasterDataDebugSection : ISignalSection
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
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteString("key", _provider.Key);
                    writer.WriteBoolean("isLoaded", _provider.IsLoaded);
                    writer.WriteNumber("lastByteCount", _provider.LastByteCount);
                    writer.WriteNumber("loadCount", _provider.LoadCount);

                    var lastLoadedAtUtc = _provider.LastLoadedAtUtc;
                    if (lastLoadedAtUtc.HasValue)
                    {
                        writer.WriteString("lastLoadedAtUtc", lastLoadedAtUtc.Value.ToString("O"));
                    }
                    else
                    {
                        writer.WriteNull("lastLoadedAtUtc");
                    }

                    var lastError = _provider.LastError;
                    if (lastError != null)
                    {
                        writer.WriteString("lastError", lastError.Message);
                    }
                    else
                    {
                        writer.WriteNull("lastError");
                    }

                    writer.WriteEndObject();
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }
        }
    }
}
