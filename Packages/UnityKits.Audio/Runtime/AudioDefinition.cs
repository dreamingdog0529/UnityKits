using System;

namespace UnityKits.Audio
{
    // 音源の定義。チャンネルと再生モデルと既定の再生設定を持ち、再生はこの定義を指定するだけで行う。チャンネルとの紐づけは定義の生成時に1回だけ作られ、後から変わらない
    public sealed class AudioDefinition
    {
        internal AudioDefinition(IAudioChannel channel, string address, AudioPlaybackMode mode, float volume, bool loop, TimeSpan? fadeIn, TimeSpan? fadeOut)
        {
            Channel = channel;
            Address = address;
            Mode = mode;
            Volume = ValidateVolume(volume);
            Loop = loop;
            FadeIn = ValidateFade(fadeIn, nameof(fadeIn));
            FadeOut = ValidateFade(fadeOut, nameof(fadeOut));
        }

        public IAudioChannel Channel { get; }

        public string Address { get; }

        public AudioPlaybackMode Mode { get; }

        public float Volume { get; }

        public bool Loop { get; }

        public TimeSpan? FadeIn { get; }

        public TimeSpan? FadeOut { get; }

        internal static float ValidateVolume(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume))
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "有限の値で指定してください");
            }

            if (volume < 0f)
            {
                return 0f;
            }

            if (volume > 1f)
            {
                return 1f;
            }

            return volume;
        }

        private static TimeSpan? ValidateFade(TimeSpan? fade, string paramName)
        {
            if (fade.HasValue && fade.Value < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(paramName, fade.Value, "0以上で指定してください");
            }

            return fade;
        }
    }
}
