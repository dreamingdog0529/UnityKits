using System;
using System.Collections.Generic;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    // Dual-capped LRU pool enforcing both entry count and exact IEC byte ceiling with O(1) touch and eviction tracking.
    internal sealed class CrowdLruPool<TKey>
        where TKey : struct, IEquatable<TKey>
    {
        private struct LruNode
        {
            public TKey Key;
            public int PayloadIndex;
            public long ByteSize;
            public int Prev;
            public int Next;
            public byte Active;
        }

        private readonly int _maxEntries;
        private readonly long _maxBytes;
        private readonly Dictionary<TKey, int> _keyToNode;
        private readonly Stack<int> _freeNodes;
        private LruNode[] _nodes;
        private int _head;
        private int _tail;
        private int _activeCount;
        private long _activeBytes;
        private int _evictionsThisFrame;

        public int MaxEntries => _maxEntries;
        public long MaxBytes => _maxBytes;
        public int ActiveCount => _activeCount;
        public long ActiveBytes => _activeBytes;
        public int EvictionsThisFrame => _evictionsThisFrame;

        public CrowdLruPool(int maxEntries, long maxBytes)
        {
            _maxEntries = Math.Max(1, maxEntries);
            _maxBytes = Math.Max(1L, maxBytes);
            _nodes = new LruNode[_maxEntries];
            _keyToNode = new Dictionary<TKey, int>(_maxEntries);
            _freeNodes = new Stack<int>(_maxEntries);
            for (var i = _maxEntries - 1; i >= 0; i--)
            {
                _freeNodes.Push(i);
            }

            _head = -1;
            _tail = -1;
        }

        public void ResetFrameEvictions() => _evictionsThisFrame = 0;

        public bool Contains(TKey key) => _keyToNode.ContainsKey(key);

        public bool TryGetAndTouch(TKey key, out int payloadIndex)
        {
            if (!_keyToNode.TryGetValue(key, out var nodeIdx))
            {
                payloadIndex = -1;
                return false;
            }

            MoveToFront(nodeIdx);
            payloadIndex = _nodes[nodeIdx].PayloadIndex;
            return true;
        }

        public bool TryPeek(TKey key, out int payloadIndex)
        {
            if (!_keyToNode.TryGetValue(key, out var nodeIdx))
            {
                payloadIndex = -1;
                return false;
            }

            payloadIndex = _nodes[nodeIdx].PayloadIndex;
            return true;
        }

        public void TouchOrInsert(
            TKey key,
            int payloadIndex,
            long byteSize,
            List<(TKey Key, int PayloadIndex)>? evictedOut = null
        )
        {
            var clampedBytes = Math.Max(0L, byteSize);
            if (_keyToNode.TryGetValue(key, out var existingIdx))
            {
                _activeBytes -= _nodes[existingIdx].ByteSize;
                _nodes[existingIdx].PayloadIndex = payloadIndex;
                _nodes[existingIdx].ByteSize = clampedBytes;
                _activeBytes += clampedBytes;
                MoveToFront(existingIdx);
                EvictUntilWithinCaps(evictedOut, protectedNode: existingIdx);
                return;
            }

            EvictForIncoming(clampedBytes, evictedOut);

            var nodeIdx = _freeNodes.Pop();
            _nodes[nodeIdx] = new LruNode
            {
                Key = key,
                PayloadIndex = payloadIndex,
                ByteSize = clampedBytes,
                Prev = -1,
                Next = _head,
                Active = 1,
            };
            if (_head >= 0)
            {
                _nodes[_head].Prev = nodeIdx;
            }
            else
            {
                _tail = nodeIdx;
            }

            _head = nodeIdx;
            _keyToNode.Add(key, nodeIdx);
            _activeCount++;
            _activeBytes += clampedBytes;
        }

        public bool Remove(TKey key, out int payloadIndex)
        {
            if (!_keyToNode.TryGetValue(key, out var nodeIdx))
            {
                payloadIndex = -1;
                return false;
            }

            payloadIndex = _nodes[nodeIdx].PayloadIndex;
            UnlinkAndRelease(nodeIdx);
            return true;
        }

        public void Clear()
        {
            _keyToNode.Clear();
            _freeNodes.Clear();
            for (var i = _nodes.Length - 1; i >= 0; i--)
            {
                _nodes[i].Active = 0;
                _freeNodes.Push(i);
            }

            _head = -1;
            _tail = -1;
            _activeCount = 0;
            _activeBytes = 0L;
        }

        private void EvictForIncoming(long incomingBytes, List<(TKey Key, int PayloadIndex)>? evictedOut)
        {
            while (
                _tail >= 0
                && (_activeCount >= _maxEntries || (_activeCount > 0 && _activeBytes + incomingBytes > _maxBytes))
            )
            {
                var victim = _tail;
                var victimKey = _nodes[victim].Key;
                var victimPayload = _nodes[victim].PayloadIndex;
                UnlinkAndRelease(victim);
                _evictionsThisFrame++;
                evictedOut?.Add((victimKey, victimPayload));
            }
        }

        private void EvictUntilWithinCaps(List<(TKey Key, int PayloadIndex)>? evictedOut, int protectedNode)
        {
            while (_tail >= 0 && _tail != protectedNode && (_activeCount > _maxEntries || _activeBytes > _maxBytes))
            {
                var victim = _tail;
                var victimKey = _nodes[victim].Key;
                var victimPayload = _nodes[victim].PayloadIndex;
                UnlinkAndRelease(victim);
                _evictionsThisFrame++;
                evictedOut?.Add((victimKey, victimPayload));
            }
        }

        private void MoveToFront(int nodeIdx)
        {
            if (nodeIdx == _head)
            {
                return;
            }

            var prev = _nodes[nodeIdx].Prev;
            var next = _nodes[nodeIdx].Next;
            if (prev >= 0)
            {
                _nodes[prev].Next = next;
            }

            if (next >= 0)
            {
                _nodes[next].Prev = prev;
            }
            else
            {
                _tail = prev;
            }

            _nodes[nodeIdx].Prev = -1;
            _nodes[nodeIdx].Next = _head;
            if (_head >= 0)
            {
                _nodes[_head].Prev = nodeIdx;
            }
            else
            {
                _tail = nodeIdx;
            }

            _head = nodeIdx;
        }

        private void UnlinkAndRelease(int nodeIdx)
        {
            var prev = _nodes[nodeIdx].Prev;
            var next = _nodes[nodeIdx].Next;
            if (prev >= 0)
            {
                _nodes[prev].Next = next;
            }
            else
            {
                _head = next;
            }

            if (next >= 0)
            {
                _nodes[next].Prev = prev;
            }
            else
            {
                _tail = prev;
            }

            _keyToNode.Remove(_nodes[nodeIdx].Key);
            _activeBytes -= _nodes[nodeIdx].ByteSize;
            _activeCount--;
            _nodes[nodeIdx].Active = 0;
            _nodes[nodeIdx].Prev = -1;
            _nodes[nodeIdx].Next = -1;
            _freeNodes.Push(nodeIdx);
        }
    }
}
