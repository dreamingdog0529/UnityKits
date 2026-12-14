using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    // Fixed 16 x 192 KiB = 3.00 MiB persistent scratch pool partitioned into three write-safety-independent buffers:
    // Ground = 1 slot (slot 0), Surface = 1 slot (slot 1), Air = 14 slots (slots 2..15).
    internal sealed class CrowdScratchPool : IDisposable
    {
        public const int SlotCount = 16;
        public const int GroundSlotCount = 1;
        public const int SurfaceSlotCount = 1;
        public const int AirSlotCount = SlotCount - GroundSlotCount - SurfaceSlotCount;
        public const int GroundSlotGlobalIndex = 0;
        public const int SurfaceSlotGlobalIndex = 1;
        public const int AirFirstSlotGlobalIndex = 2;
        public const int BytesPerSlot = 192 * 1024;
        public const int TotalBytes = SlotCount * BytesPerSlot;

        private NativeArray<byte> _groundBuffer;
        private NativeArray<byte> _surfaceBuffer;
        private NativeArray<byte> _airBuffer;
        private bool _groundLeased;
        private bool _surfaceLeased;
        private bool _airLeased;
        private bool _disposed;

        public int AllocatedBytes =>
            (_groundBuffer.IsCreated ? _groundBuffer.Length : 0)
            + (_surfaceBuffer.IsCreated ? _surfaceBuffer.Length : 0)
            + (_airBuffer.IsCreated ? _airBuffer.Length : 0);

        public CrowdScratchPool()
        {
            try
            {
                _groundBuffer = new NativeArray<byte>(
                    GroundSlotCount * BytesPerSlot,
                    Allocator.Persistent,
                    NativeArrayOptions.ClearMemory
                );
                _surfaceBuffer = new NativeArray<byte>(
                    SurfaceSlotCount * BytesPerSlot,
                    Allocator.Persistent,
                    NativeArrayOptions.ClearMemory
                );
                _airBuffer = new NativeArray<byte>(
                    AirSlotCount * BytesPerSlot,
                    Allocator.Persistent,
                    NativeArrayOptions.ClearMemory
                );
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public NativeArray<byte> GroundBuffer
        {
            get
            {
                ThrowIfDisposed();
                return _groundBuffer;
            }
        }

        public NativeArray<byte> SurfaceBuffer
        {
            get
            {
                ThrowIfDisposed();
                return _surfaceBuffer;
            }
        }

        public NativeArray<byte> AirBuffer
        {
            get
            {
                ThrowIfDisposed();
                return _airBuffer;
            }
        }

        public void BeginModeLease(LocomotionMode mode)
        {
            ThrowIfDisposed();
            switch (mode)
            {
                case LocomotionMode.Ground:
                    if (_groundLeased)
                    {
                        throw new InvalidOperationException("Ground scratch slot is already leased.");
                    }

                    _groundLeased = true;
                    break;
                case LocomotionMode.Surface:
                    if (_surfaceLeased)
                    {
                        throw new InvalidOperationException("Surface scratch slot is already leased.");
                    }

                    _surfaceLeased = true;
                    break;
                case LocomotionMode.Air:
                    if (_airLeased)
                    {
                        throw new InvalidOperationException("Air scratch slots are already leased.");
                    }

                    _airLeased = true;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown LocomotionMode.");
            }
        }

        public void EndModeLease(LocomotionMode mode)
        {
            switch (mode)
            {
                case LocomotionMode.Ground:
                    _groundLeased = false;
                    break;
                case LocomotionMode.Surface:
                    _surfaceLeased = false;
                    break;
                case LocomotionMode.Air:
                    _airLeased = false;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown LocomotionMode.");
            }
        }

        public bool IsModeLeased(LocomotionMode mode) =>
            mode switch
            {
                LocomotionMode.Ground => _groundLeased,
                LocomotionMode.Surface => _surfaceLeased,
                LocomotionMode.Air => _airLeased,
                _ => false,
            };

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

            if (slotIndex == GroundSlotGlobalIndex)
            {
                return _groundBuffer.GetSubArray(byteOffsetWithinSlot, byteLength).Reinterpret<T>(1);
            }

            if (slotIndex == SurfaceSlotGlobalIndex)
            {
                return _surfaceBuffer.GetSubArray(byteOffsetWithinSlot, byteLength).Reinterpret<T>(1);
            }

            var localAirIndex = slotIndex - AirFirstSlotGlobalIndex;
            var airOffset = localAirIndex * BytesPerSlot + byteOffsetWithinSlot;
            return _airBuffer.GetSubArray(airOffset, byteLength).Reinterpret<T>(1);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _groundLeased = false;
            _surfaceLeased = false;
            _airLeased = false;

            if (_airBuffer.IsCreated)
            {
                _airBuffer.Dispose();
            }

            if (_surfaceBuffer.IsCreated)
            {
                _surfaceBuffer.Dispose();
            }

            if (_groundBuffer.IsCreated)
            {
                _groundBuffer.Dispose();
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
