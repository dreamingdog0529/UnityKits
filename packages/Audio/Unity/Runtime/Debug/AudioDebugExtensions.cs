using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Audio.Debug
{
    public static class AudioDebugExtensions
    {
        public const double DefaultVolumeStep = 0.05;
        public const double DefaultPitchStep = 0.05;
        public const double MinVolume = 0.0;
        public const double MaxVolume = 1.0;
        public const double MinPitch = 0.25;
        public const double MaxPitch = 3.0;
        private const int GlobalControlCount = 4;
        private const int ControlsPerChannel = 5;

        public static IDisposable BindDebug<TChannels>(
            this IAudio<TChannels> audio,
            SignalHost host,
            string sectionName = "audio",
            string controlPrefix = "audio",
            double volumeStep = DefaultVolumeStep,
            double pitchStep = DefaultPitchStep
        )
            where TChannels : AudioChannel
        {
            if (audio is null)
            {
                throw new ArgumentNullException(nameof(audio));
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

            if (double.IsNaN(volumeStep) || double.IsInfinity(volumeStep) || volumeStep <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(volumeStep),
                    volumeStep,
                    "Volume step must be a finite positive number."
                );
            }

            if (double.IsNaN(pitchStep) || double.IsInfinity(pitchStep) || pitchStep <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pitchStep),
                    pitchStep,
                    "Pitch step must be a finite positive number."
                );
            }

            var channels = audio.AllChannels;
            var controls = new List<ISignalNode>(GlobalControlCount + (channels.Count * ControlsPerChannel))
            {
                SignalNode.Button($"{controlPrefix}.stopAll", audio.StopAll, label: "Stop All Audio"),
                SignalNode.Toggle(
                    $"{controlPrefix}.muteAll",
                    () => audio.Channels.IsMuted,
                    muted => audio.Channels.SetMuted(muted),
                    label: "Mute All Audio"
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.pauseAll",
                    () => audio.Channels.IsPaused,
                    paused => audio.Channels.SetPaused(paused),
                    label: "Pause All Audio"
                ),
                SignalNode.Button(
                    $"{controlPrefix}.resetAll",
                    () =>
                    {
                        audio.Channels.Reset();
                        var all = audio.AllChannels;
                        for (var i = 0; i < all.Count; i++)
                        {
                            all[i].Reset();
                        }
                    },
                    label: "Reset All Channels"
                ),
            };

            for (var i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                var suffix = string.IsNullOrEmpty(channel.Path) ? "root" : channel.Path;
                var idBase = $"{controlPrefix}.{suffix}";
                controls.Add(
                    SignalNode.Slider(
                        $"{idBase}.volume",
                        MinVolume,
                        MaxVolume,
                        () => channel.Volume,
                        v =>
                        {
                            if (double.IsNaN(v) || double.IsInfinity(v))
                            {
                                return;
                            }

                            channel.SetVolume((float)Math.Clamp(v, MinVolume, MaxVolume));
                        },
                        step: volumeStep,
                        label: $"{suffix} Volume"
                    )
                );
                controls.Add(
                    SignalNode.Slider(
                        $"{idBase}.pitch",
                        MinPitch,
                        MaxPitch,
                        () => channel.Pitch,
                        v =>
                        {
                            if (double.IsNaN(v) || double.IsInfinity(v))
                            {
                                return;
                            }

                            channel.SetPitch((float)Math.Clamp(v, MinPitch, MaxPitch));
                        },
                        step: pitchStep,
                        label: $"{suffix} Pitch"
                    )
                );
                controls.Add(
                    SignalNode.Toggle(
                        $"{idBase}.muted",
                        () => channel.IsMuted,
                        muted => channel.SetMuted(muted),
                        label: $"{suffix} Muted"
                    )
                );
                controls.Add(
                    SignalNode.Toggle(
                        $"{idBase}.paused",
                        () => channel.IsPaused,
                        paused => channel.SetPaused(paused),
                        label: $"{suffix} Paused"
                    )
                );
                controls.Add(SignalNode.Button($"{idBase}.stop", () => audio.Stop(channel), label: $"Stop {suffix}"));
            }

            return host.Register(new AudioDebugSection<TChannels>(audio, sectionName), controls);
        }

        private sealed class AudioDebugSection<TChannels> : ISignalSection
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
                        volume = ch.Volume,
                        effectiveVolume = ch.EffectiveVolume,
                        isMuted = ch.IsMuted,
                        isEffectivelyMuted = ch.IsEffectivelyMuted,
                        isPaused = ch.IsPaused,
                        isEffectivelyPaused = ch.IsEffectivelyPaused,
                        pitch = ch.Pitch,
                        effectivePitch = ch.EffectivePitch,
                        isPlaying = ch.IsPlaying,
                        currentAddress = ch.CurrentAddress,
                    };
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        isGloballyMuted = _audio.Channels.IsMuted,
                        isGloballyPaused = _audio.Channels.IsPaused,
                        channels = channelDtos,
                    }
                );
            }
        }
    }
}
