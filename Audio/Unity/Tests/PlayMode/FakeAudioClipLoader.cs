using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.Tests
{
    public sealed class FakeAudioClipLoader : IAudioClipLoader
    {
        private const float DefaultToneFrequency = 440f;
        private const float DefaultToneDurationSeconds = 0.5f;

        private readonly List<FakeHandle> _handles = new();
        private readonly float _durationSeconds;
        private readonly bool _throwOnDispose;

        public FakeAudioClipLoader(float durationSeconds = DefaultToneDurationSeconds, bool throwOnDispose = false)
        {
            _durationSeconds = durationSeconds;
            _throwOnDispose = throwOnDispose;
        }

        public int LoadCount { get; private set; }

        public int ReleasedCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _handles.Count; i++)
                {
                    if (_handles[i].Disposed)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public ValueTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadCount++;
            var clip = AudioTestTone.Create(DefaultToneFrequency, _durationSeconds, address);
            var handle = new FakeHandle(clip, _throwOnDispose);
            _handles.Add(handle);
            return new ValueTask<AudioClipLease>(new AudioClipLease(clip, handle));
        }

        private sealed class FakeHandle : IDisposable
        {
            private readonly bool _throwOnDispose;
            private AudioClip? _clip;

            public FakeHandle(AudioClip clip, bool throwOnDispose)
            {
                _clip = clip;
                _throwOnDispose = throwOnDispose;
            }

            public bool Disposed => _clip == null;

            public void Dispose()
            {
                if (_clip is { } clip)
                {
                    _clip = null;
                    UnityEngine.Object.Destroy(clip);
                    if (_throwOnDispose)
                    {
                        throw new InvalidOperationException("Simulated lease dispose failure.");
                    }
                }
            }
        }
    }
}
