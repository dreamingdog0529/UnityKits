using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    // Doubly-linked cyclic bucket Dial queue for bounded-integer shortest-path integration in Burst jobs.
    // Unlinks nodes before re-insertion on decrease-key so cycles can never form.
    internal struct CrowdDialQueue
    {
        public const int BucketCount = 256;
        public const int BucketMask = BucketCount - 1;

        public NativeArray<int> BucketHeads;
        public NativeArray<int> Prev;
        public NativeArray<int> Next;
        public NativeArray<int> NodeBucket;
        public int Count;
        public int Cursor;

        public static CrowdDialQueue Initialize(
            NativeArray<int> bucketHeads,
            NativeArray<int> prev,
            NativeArray<int> next,
            NativeArray<int> nodeBucket,
            int nodeCount
        )
        {
            for (var b = 0; b < BucketCount; b++)
            {
                bucketHeads[b] = -1;
            }

            for (var i = 0; i < nodeCount; i++)
            {
                prev[i] = -1;
                next[i] = -1;
                nodeBucket[i] = -1;
            }

            return new CrowdDialQueue
            {
                BucketHeads = bucketHeads,
                Prev = prev,
                Next = next,
                NodeBucket = nodeBucket,
                Count = 0,
                Cursor = 0,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PushOrDecrease(int node, int distance)
        {
            var oldBucket = NodeBucket[node];
            if (oldBucket >= 0)
            {
                Unlink(node, oldBucket);
            }
            else
            {
                Count++;
            }

            var bucket = distance & BucketMask;
            var head = BucketHeads[bucket];
            Prev[node] = -1;
            Next[node] = head;
            if (head >= 0)
            {
                Prev[head] = node;
            }

            BucketHeads[bucket] = node;
            NodeBucket[node] = bucket;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int PopMin()
        {
            if (Count <= 0)
            {
                return -1;
            }

            var scanned = 0;
            while (BucketHeads[Cursor] < 0 && scanned < BucketCount)
            {
                Cursor = (Cursor + 1) & BucketMask;
                scanned++;
            }

            var head = BucketHeads[Cursor];
            if (head < 0)
            {
                Count = 0;
                return -1;
            }

            Unlink(head, Cursor);
            Count--;
            return head;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Unlink(int node, int bucket)
        {
            var p = Prev[node];
            var n = Next[node];
            if (p >= 0)
            {
                Next[p] = n;
            }
            else
            {
                BucketHeads[bucket] = n;
            }

            if (n >= 0)
            {
                Prev[n] = p;
            }

            Prev[node] = -1;
            Next[node] = -1;
            NodeBucket[node] = -1;
        }
    }

    // Pointer-backed variant of CrowdDialQueue for parallel multi-slot IJobParallelFor workers sharing CrowdScratchPool.
    internal unsafe struct CrowdDialQueuePtr
    {
        public const int BucketCount = CrowdDialQueue.BucketCount;
        public const int BucketMask = CrowdDialQueue.BucketMask;

        [NativeDisableUnsafePtrRestriction]
        public int* BucketHeads;

        [NativeDisableUnsafePtrRestriction]
        public int* Prev;

        [NativeDisableUnsafePtrRestriction]
        public int* Next;

        [NativeDisableUnsafePtrRestriction]
        public int* NodeBucket;

        public int Count;
        public int Cursor;

        public static CrowdDialQueuePtr Initialize(byte* scratchSlotPtr, int nodeCount)
        {
            var heads = (int*)scratchSlotPtr;
            var prev = heads + BucketCount;
            var next = prev + nodeCount;
            var nodeBucket = next + nodeCount;

            for (var b = 0; b < BucketCount; b++)
            {
                heads[b] = -1;
            }

            for (var i = 0; i < nodeCount; i++)
            {
                prev[i] = -1;
                next[i] = -1;
                nodeBucket[i] = -1;
            }

            return new CrowdDialQueuePtr
            {
                BucketHeads = heads,
                Prev = prev,
                Next = next,
                NodeBucket = nodeBucket,
                Count = 0,
                Cursor = 0,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PushOrDecrease(int node, int distance)
        {
            var oldBucket = NodeBucket[node];
            if (oldBucket >= 0)
            {
                Unlink(node, oldBucket);
            }
            else
            {
                Count++;
            }

            var bucket = distance & BucketMask;
            var head = BucketHeads[bucket];
            Prev[node] = -1;
            Next[node] = head;
            if (head >= 0)
            {
                Prev[head] = node;
            }

            BucketHeads[bucket] = node;
            NodeBucket[node] = bucket;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int PopMin()
        {
            if (Count <= 0)
            {
                return -1;
            }

            var scanned = 0;
            while (BucketHeads[Cursor] < 0 && scanned < BucketCount)
            {
                Cursor = (Cursor + 1) & BucketMask;
                scanned++;
            }

            var head = BucketHeads[Cursor];
            if (head < 0)
            {
                Count = 0;
                return -1;
            }

            Unlink(head, Cursor);
            Count--;
            return head;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Unlink(int node, int bucket)
        {
            var p = Prev[node];
            var n = Next[node];
            if (p >= 0)
            {
                Next[p] = n;
            }
            else
            {
                BucketHeads[bucket] = n;
            }

            if (n >= 0)
            {
                Prev[n] = p;
            }

            Prev[node] = -1;
            Next[node] = -1;
            NodeBucket[node] = -1;
        }
    }
}
