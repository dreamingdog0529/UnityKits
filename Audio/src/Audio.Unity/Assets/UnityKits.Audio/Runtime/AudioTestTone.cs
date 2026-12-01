#nullable enable
using UnityEngine;

namespace UnityKits.Audio
{
    /// <summary>
    /// テストや設定画面の音量確認に使う、生成トーンクリップのファクトリ。
    /// 実音声アセットが無い場面でも音声まわりの動作を確認できるようにするためのもの。
    /// </summary>
    public static class AudioTestTone
    {
        /// <summary>サイン波の短いトーンを生成する。末尾で減衰させ、クリックノイズを避ける</summary>
        public static AudioClip Create(float frequency = 880f, float durationSeconds = 0.25f, string name = "TestTone")
        {
            const int sampleRate = 44100;
            var sampleCount = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSeconds));
            var samples = new float[sampleCount];
            for (var i = 0; i < sampleCount; i++)
            {
                var t = (float)i / sampleRate;
                var envelope = 1f - (float)i / sampleCount;
                samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * envelope * 0.5f;
            }

            var clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
