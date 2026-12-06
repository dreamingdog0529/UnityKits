using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Audio.Debug
{
    public static class AudioDebugExtensions
    {
        public const double DefaultVolumeStep = 0.05;

        public static IDisposable BindDebug<TChannels>(this IAudio<TChannels> audio, DebugHub hub, string sectionName = "audio", string controlPrefix = "audio", double volumeStep = DefaultVolumeStep)
            where TChannels : AudioChannel
        {
            if (audio is null)
                throw new ArgumentNullException(nameof(audio));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var controls = new List<DebugControl> { new DebugButton($"{controlPrefix}.stopAll", audio.StopAll, label: "Stop All Audio") };

            var channels = audio.AllChannels;
            for (var i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                var suffix = string.IsNullOrEmpty(channel.Path) ? "root" : channel.Path;
                var idBase = $"{controlPrefix}.{suffix}";
                controls.Add(new DebugSlider($"{idBase}.volume", 0.0, 1.0, () => channel.Volume.CurrentValue, v => channel.SetVolume((float)v), step: volumeStep, label: $"{suffix} Volume"));
                controls.Add(new DebugToggle($"{idBase}.muted", () => channel.IsMuted.CurrentValue, channel.SetMuted, label: $"{suffix} Muted"));
                controls.Add(new DebugButton($"{idBase}.stop", () => audio.Stop(channel), label: $"Stop {suffix}"));
            }

            return hub.Register(new AudioDebugSection<TChannels>(audio, sectionName), controls);
        }

        private sealed class AudioDebugSection<TChannels> : IDebugSection
            where TChannels : AudioChannel
        {
            private readonly IAudio<TChannels> _audio;

            public AudioDebugSection(IAudio<TChannels> audio, string name)
            {
                _audio = audio;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var all = _audio.AllChannels;
                var channelDtos = new object[all.Count];
                for (var i = 0; i < all.Count; i++)
                {
                    var ch = all[i];
                    channelDtos[i] = new
                    {
                        name = ch.Name,
                        path = ch.Path,
                        parentPath = ch.Parent?.Path,
                        volume = ch.Volume.CurrentValue,
                        effectiveVolume = ch.EffectiveVolume.CurrentValue,
                        isMuted = ch.IsMuted.CurrentValue,
                        isEffectivelyMuted = ch.IsEffectivelyMuted.CurrentValue,
                    };
                }

                return JsonSerializer.SerializeToElement(new { channels = channelDtos });
            }
        }
    }
}
