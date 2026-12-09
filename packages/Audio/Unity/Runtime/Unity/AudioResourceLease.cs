using System;
using UnityEngine.Audio;

namespace UnityKits.Audio
{
    public readonly struct AudioResourceLease : IDisposable
    {
        private readonly IDisposable? _releaseHandle;

        public AudioResourceLease(AudioResource resource, IDisposable? releaseHandle = null)
        {
            Resource = resource != null ? resource : throw new ArgumentNullException(nameof(resource));
            _releaseHandle = releaseHandle;
        }

        public AudioResource Resource { get; }

        public void Dispose() => _releaseHandle?.Dispose();
    }
}
