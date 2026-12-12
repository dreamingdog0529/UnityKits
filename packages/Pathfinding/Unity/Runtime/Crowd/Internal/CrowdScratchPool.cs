using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    // Fixed 16 x 192 KiB = 3.00 MiB persistent scratch pool shared across parallel Burst workers to prevent Allocator.Temp growth or spikes.
    internal sealed class CrowdScratchPool : IDisposable
    {
        public const int SlotCount = 16;
        public const int BytesPerSlot = 192 * 1024;
        public const int TotalBytes = SlotCount * BytesPerSlot;

        private NativeArray<byte> _backingBuffer;
        private bool _disposed;

        public int AllocatedBytes => _backingBuffer.IsCreated ? _backingBuffer.Length : 0;

        public CrowdScratchPool()
        {
            _backingBuffer = new NativeArray<byte>(TotalBytes, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        public NativeArray<byte> RawBuffer
        {
            get
            {
                ThrowIfDisposed();
                return _backingBuffer;
            }
        }

        public NativeArray<T> GetSlotSlice<T>(int slotIndex, int byteOffsetWithinSlot, int elementCount)
            where T : unmanaged
        {
            ThrowIfDisposed();
            if ((uint)slotIndex >= SlotCount)
            {
                throw new ArgumentOutOfRangeException(nameof(slotIndex));
            }

            var elemSize = UnsafeUtility.SizeOf<T>();
            var byteLength = elementCount * elemSize;
            if (byteOffsetWithinSlot < 0 || byteOffsetWithinSlot + byteLength > BytesPerSlot)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(elementCount),
                    $"Requested slice ({byteOffsetWithinSlot}+{byteLength}B) exceeds slot capacity ({BytesPerSlot}B)."
                );
            }

            var globalOffset = slotIndex * BytesPerSlot + byteOffsetWithinSlot;
            return _backingBuffer.GetSubArray(globalOffset, byteLength).Reinterpret<T>(1);
        }

        public NativeArray<T> GetWholePoolSlice<T>(int elementCount)
            where T : unmanaged
        {
            ThrowIfDisposed();
            var elemSize = UnsafeUtility.SizeOf<T>();
            var byteLength = elementCount * elemSize;
            if (byteLength < 0 || byteLength > TotalBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(elementCount),
                    $"Requested pool slice ({byteLength}B) exceeds pool capacity ({TotalBytes}B)."
                );
            }

            return _backingBuffer.GetSubArray(0, byteLength).Reinterpret<T>(1);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_backingBuffer.IsCreated)
            {
                _backingBuffer.Dispose();
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(CrowdScratchPool));
            }
        }
    }
}
