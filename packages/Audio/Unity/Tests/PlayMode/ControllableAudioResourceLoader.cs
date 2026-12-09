using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Audio.Tests
{
    public sealed class ControllableAudioResourceLoader : IAudioResourceLoader
    {
        private const float ToneFrequency = 440f;
        private const float ToneDurationSeconds = 0.5f;

        private readonly Dictionary<string, TaskCompletionSource<AudioResourceLease>> _pending = new();
        private readonly HashSet<string> _failing = new();
        private readonly List<ControllableHandle> _handles = new();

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

        public void FailOn(string address) => _failing.Add(address);

        public void PendOn(string address) => _pending[address] = new TaskCompletionSource<AudioResourceLease>();

        public void Complete(string address)
        {
            var completion = _pending[address];
            _pending.Remove(address);
            completion.TrySetResult(MakeLease(address));
        }

        public ValueTask<AudioResourceLease> LoadAsync(string address, CancellationToken cancellationToken = default)
        {
            LoadCount++;
            if (_failing.Contains(address))
            {
                return new ValueTask<AudioResourceLease>(
                    Task.FromException<AudioResourceLease>(new InvalidOperationException($"Failed to load: {address}"))
                );
            }

            if (_pending.TryGetValue(address, out var completion))
            {
                return new ValueTask<AudioResourceLease>(completion.Task);
            }

            return new ValueTask<AudioResourceLease>(MakeLease(address));
        }

        private AudioResourceLease MakeLease(string address)
        {
            var clip = AudioTestTone.Create(ToneFrequency, ToneDurationSeconds, address);
            var handle = new ControllableHandle(clip);
            _handles.Add(handle);
            return new AudioResourceLease(clip, handle);
        }

        private sealed class ControllableHandle : IDisposable
        {
            private AudioClip? _clip;

            public ControllableHandle(AudioClip clip) => _clip = clip;

            public bool Disposed => _clip == null;

            public void Dispose()
            {
                if (_clip is { } clip)
                {
                    UnityEngine.Object.Destroy(clip);
                    _clip = null;
                }
            }
        }
    }
}
