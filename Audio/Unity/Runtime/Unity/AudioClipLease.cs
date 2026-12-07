using System;
using UnityEngine;

namespace UnityKits.Audio.Unity
{
    public readonly struct AudioClipLease : IDisposable
    {
        private readonly IDisposable? _releaseHandle;

        public AudioClipLease(AudioClip clip, IDisposable? releaseHandle = null)
        {
            Clip = clip != null ? clip : throw new ArgumentNullException(nameof(clip));
            _releaseHandle = releaseHandle;
        }

        public AudioClip Clip { get; }

        public void Dispose() => _releaseHandle?.Dispose();
    }
}
