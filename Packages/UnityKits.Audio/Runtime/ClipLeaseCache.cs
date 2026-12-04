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
        private readonly Dictionary<string, UniTaskCompletionSource<AudioClip>> _inFlight = new(StringComparer.Ordinal);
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
            if (_disposed || disposeToken.IsCancellationRequested)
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
                return AwaitSharedAsync(existing.Task, callerToken);
            }

            // UniTask.Preserve() only memoizes after GetResult and still delegates pending OnCompleted calls to a single-continuation core;
            // UniTaskCompletionSource<T> maintains a continuation list so any number of concurrent callers can await one in-flight load.
            var completion = new UniTaskCompletionSource<AudioClip>();
            _inFlight[address] = completion;
            LoadIntoCompletionAsync(address, channelPath, disposeToken, completion).Forget();
            return AwaitSharedAsync(completion.Task, callerToken);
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

        private async UniTaskVoid LoadIntoCompletionAsync(string address, string channelPath, CancellationToken disposeToken, UniTaskCompletionSource<AudioClip> completion)
        {
            AudioClipLease lease;
            try
            {
                lease = await _clipLoader.LoadAsync(address, disposeToken);
            }
            catch (OperationCanceledException) when (_disposed || disposeToken.IsCancellationRequested)
            {
                RemoveInFlight(address, completion);
                completion.TrySetException(new ObjectDisposedException(nameof(AudioEngine)));
                return;
            }
            catch (OperationCanceledException exception)
            {
                RemoveInFlight(address, completion);
                completion.TrySetCanceled(exception.CancellationToken);
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Failed to load audio clip '{Address}' on channel '{ChannelPath}'.", address, channelPath);
                RemoveInFlight(address, completion);
                completion.TrySetException(exception);
                return;
            }

            if (_disposed || disposeToken.IsCancellationRequested)
            {
                AudioEngine.DisposeLeaseSafely(lease, address, _logger);
                RemoveInFlight(address, completion);
                completion.TrySetException(new ObjectDisposedException(nameof(AudioEngine)));
                return;
            }

            _cached[address] = lease;
            RemoveInFlight(address, completion);
            completion.TrySetResult(lease.Clip);
        }

        private void RemoveInFlight(string address, UniTaskCompletionSource<AudioClip> completion)
        {
            // Compare by reference so settling an earlier load never removes a newer retry's entry.
            if (_inFlight.TryGetValue(address, out var current) && ReferenceEquals(current, completion))
            {
                _inFlight.Remove(address);
            }
        }

        private static UniTask<AudioClip> AwaitSharedAsync(UniTask<AudioClip> sharedTask, CancellationToken callerToken)
        {
            if (!callerToken.CanBeCanceled)
            {
                return sharedTask;
            }

            if (callerToken.IsCancellationRequested)
            {
                // Observe the shared task with a no-op handler so a sole canceled caller does not leave a later fault unobserved.
                sharedTask.Forget(static _ => { });
                return UniTask.FromCanceled<AudioClip>(callerToken);
            }

            return sharedTask.AttachExternalCancellation(callerToken);
        }
    }
}
