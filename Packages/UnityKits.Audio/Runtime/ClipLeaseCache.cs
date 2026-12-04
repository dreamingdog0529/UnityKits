using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class ClipLeaseCache : IDisposable
    {
        private readonly IAudioClipLoader _clipLoader;
        private readonly ILogger _logger;
        private readonly Dictionary<string, AudioClipLease> _cached = new(StringComparer.Ordinal);
        private readonly Dictionary<string, UniTask<AudioClip>> _inFlight = new(StringComparer.Ordinal);
        private bool _disposed;

        public ClipLeaseCache(IAudioClipLoader clipLoader, ILogger logger)
        {
            _clipLoader = clipLoader;
            _logger = logger;
        }

        public bool TryGetCached(string address, out AudioClip? clip)
        {
            if (!_disposed && _cached.TryGetValue(address, out var lease))
            {
                clip = lease.Clip;
                return true;
            }

            clip = null;
            return false;
        }

        public UniTask<AudioClip> GetOrLoadAsync(string address, string channelPath, CancellationToken disposeToken, CancellationToken callerToken)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(AudioEngine));
            }

            callerToken.ThrowIfCancellationRequested();

            if (_cached.TryGetValue(address, out var cached))
            {
                return UniTask.FromResult(cached.Clip);
            }

            if (_inFlight.TryGetValue(address, out var existing))
            {
                return AwaitSharedAsync(existing, callerToken);
            }

            var loadTask = LoadAndCacheAsync(address, channelPath, disposeToken);
            if (loadTask.Status == UniTaskStatus.Pending)
            {
                var preserved = loadTask.Preserve();
                _inFlight[address] = preserved;
                return AwaitSharedAsync(preserved, callerToken);
            }

            return loadTask;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var entry in _cached)
            {
                AudioEngine.DisposeLeaseSafely(entry.Value, entry.Key, _logger);
            }

            _cached.Clear();
            _inFlight.Clear();
        }

        private async UniTask<AudioClip> LoadAndCacheAsync(string address, string channelPath, CancellationToken disposeToken)
        {
            try
            {
                var lease = await _clipLoader.LoadAsync(address, disposeToken);
                if (_disposed)
                {
                    AudioEngine.DisposeLeaseSafely(lease, address, _logger);
                    throw new ObjectDisposedException(nameof(AudioEngine));
                }

                _cached[address] = lease;
                return lease.Clip;
            }
            catch (OperationCanceledException) when (_disposed)
            {
                throw new ObjectDisposedException(nameof(AudioEngine));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Failed to load audio clip '{Address}' on channel '{ChannelPath}'.", address, channelPath);
                throw;
            }
            finally
            {
                _inFlight.Remove(address);
            }
        }

        private static async UniTask<AudioClip> AwaitSharedAsync(UniTask<AudioClip> sharedTask, CancellationToken callerToken)
        {
            if (!callerToken.CanBeCanceled)
            {
                return await sharedTask;
            }

            try
            {
                return await sharedTask.AttachExternalCancellation(callerToken);
            }
            catch (OperationCanceledException)
            {
                // Do not leave sharedTask unobserved after external cancellation, or UniTask will report an unobserved exception if the detaching caller was the sole awaiter.
                sharedTask.Forget(static _ => { });
                throw;
            }
        }
    }
}
