using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Time.Debug
{
    /// <summary>
    /// <see cref="Time{TChannels}"/> を <see cref="SignalHost"/> へ接続するための拡張メソッド群です。
    /// </summary>
    public static class TimeDebugExtensions
    {
        /// <summary>
        /// デバッグ用倍率スライダーの既定の最大値です。
        /// </summary>
        public const double DefaultMaxScale = 4.0;

        /// <summary>
        /// デバッグ用倍率スライダーの既定の刻み幅です。
        /// </summary>
        public const double DefaultScaleStep = 0.05;

        /// <summary>
        /// 1 フレーム送りボタンの既定の経過時間（秒）です。
        /// </summary>
        public const float DefaultStepFrameDeltaTime = 1f / 60f;

        /// <summary>
        /// <see cref="Time{TChannels}"/> のスナップショットセクションと操作コントロール群を <see cref="SignalHost"/> へ登録します。
        /// </summary>
        /// <typeparam name="TChannels">チャネル定義型。</typeparam>
        /// <param name="time">接続対象の <see cref="Time{TChannels}"/>。</param>
        /// <param name="host">登録先の <see cref="SignalHost"/>。</param>
        /// <param name="sectionName">スナップショットのセクション名。</param>
        /// <param name="controlPrefix">コントロール ID の接頭辞。</param>
        /// <param name="maxScale">倍率スライダーの最大値（正の有限値かつ <see cref="float.MaxValue"/> 以下）。</param>
        /// <param name="scaleStep">倍率スライダーの刻み幅（非負の有限値）。</param>
        /// <param name="stepFrameDeltaTime">1 フレーム送り時の非スケール経過時間（非負の有限値）。</param>
        /// <returns>破棄するとセクションとコントロール群の登録を解除するハンドル。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="time"/> または <paramref name="host"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="sectionName"/> または <paramref name="controlPrefix"/> が空または空白のみの場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxScale"/>、<paramref name="scaleStep"/>、または <paramref name="stepFrameDeltaTime"/> が有効範囲外の場合。</exception>
        public static IDisposable BindDebug<TChannels>(
            this Time<TChannels> time,
            SignalHost host,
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
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            if (!(maxScale > 0d && maxScale <= float.MaxValue))
                throw new ArgumentOutOfRangeException(
                    nameof(maxScale),
                    maxScale,
                    "Max scale must be a positive finite number within float range."
                );
            if (!(scaleStep >= 0d && scaleStep < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException(
                    nameof(scaleStep),
                    scaleStep,
                    "Scale step must be a non-negative finite number."
                );
            if (!(stepFrameDeltaTime >= 0f && stepFrameDeltaTime < float.PositiveInfinity))
                throw new ArgumentOutOfRangeException(
                    nameof(stepFrameDeltaTime),
                    stepFrameDeltaTime,
                    "Step frame delta time must be a non-negative finite number."
                );

            var controls = new List<ISignalNode>
            {
                SignalNode.Button(
                    $"{controlPrefix}.pauseAll",
                    () => time.PauseAll(),
                    label: "Pause All",
                    isEnabled: () => !time.IsGloballyPaused
                ),
                SignalNode.Button(
                    $"{controlPrefix}.resumeAll",
                    () => time.ResumeAll(),
                    label: "Resume All",
                    isEnabled: () => time.IsGloballyPaused
                ),
                SignalNode.Button(
                    $"{controlPrefix}.stepFrame",
                    () => time.StepFrame(stepFrameDeltaTime),
                    label: "Step Frame"
                ),
                SignalNode.Button($"{controlPrefix}.resetAll", () => time.ResetAll(), label: "Reset All"),
            };

            var channels = time.AllChannels;
            for (var i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                var idBase = $"{controlPrefix}.{channel.Path}";
                controls.Add(
                    SignalNode.Toggle(
                        $"{idBase}.paused",
                        () => channel.IsPaused,
                        v => channel.IsPaused = v,
                        label: $"{channel.Path} Paused"
                    )
                );
                controls.Add(
                    SignalNode.Slider(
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

            return host.Register(new TimeDebugSection<TChannels>(time, sectionName), controls);
        }

        private sealed class TimeDebugSection<TChannels> : ISignalSection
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
                using var stream = new MemoryStream(256 + (all.Count * 160));
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteBoolean("isGloballyPaused", _time.IsGloballyPaused);
                    writer.WriteStartArray("channels");
                    for (var i = 0; i < all.Count; i++)
                    {
                        var ch = all[i];
                        writer.WriteStartObject();
                        writer.WriteString("name", ch.Name);
                        writer.WriteString("path", ch.Path);
                        if (ch.Parent is null)
                        {
                            writer.WriteNull("parentPath");
                        }
                        else
                        {
                            writer.WriteString("parentPath", ch.Parent.Path);
                        }

                        writer.WriteNumber("scale", SanitizeFloat(ch.Scale));
                        writer.WriteNumber("effectiveScale", SanitizeFloat(ch.EffectiveScale));
                        writer.WriteBoolean("isPaused", ch.IsPaused);
                        writer.WriteBoolean("isEffectivelyPaused", ch.IsEffectivelyPaused);
                        writer.WriteNumber("deltaTime", SanitizeFloat(ch.DeltaTime));
                        writer.WriteNumber("elapsedTime", SanitizeDouble(ch.ElapsedTime));
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }

            private static float SanitizeFloat(float value)
            {
                return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
            }

            private static double SanitizeDouble(double value)
            {
                return double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
            }
        }
    }
}
