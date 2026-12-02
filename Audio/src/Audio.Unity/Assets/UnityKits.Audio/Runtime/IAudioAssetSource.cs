#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Audio
{
    public interface IAudioAssetSource
    {
        UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default);
    }

    public interface IAudioClipLease : IDisposable
    {
        AudioClip Clip { get; }
    }
}
