using UnityEngine;

namespace UnityKits.Audio.Tests
{
    internal static class AudioTestTone
    {
        private const int SampleRate = 44100;
        private const int ChannelCount = 1;
        private const float DefaultFrequency = 880f;
        private const float DefaultDurationSeconds = 0.25f;
        private const float TwoPi = 2f * Mathf.PI;
        private const float PeakAmplitude = 0.5f;

        public static AudioClip Create(
            float frequency = DefaultFrequency,
            float durationSeconds = DefaultDurationSeconds,
            string name = "TestTone"
        )
        {
            var sampleCount = Mathf.Max(1, Mathf.RoundToInt(SampleRate * durationSeconds));
            var samples = new float[sampleCount];
            for (var i = 0; i < sampleCount; i++)
            {
                var t = (float)i / SampleRate;
                var envelope = 1f - ((float)i / sampleCount);
                samples[i] = Mathf.Sin(TwoPi * frequency * t) * envelope * PeakAmplitude;
            }

            var clip = AudioClip.Create(name, sampleCount, ChannelCount, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
