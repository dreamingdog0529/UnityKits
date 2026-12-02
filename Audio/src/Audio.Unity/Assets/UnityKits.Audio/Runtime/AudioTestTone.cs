#nullable enable
using UnityEngine;

namespace UnityKits.Audio
{
    public static class AudioTestTone
    {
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
