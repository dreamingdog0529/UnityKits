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
            public byte Pinned;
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
        private int _pinnedCount;

        public int MaxEntries => _maxEntries;
        public long MaxBytes => _maxBytes;
        public int ActiveCount => _activeCount;
        public long ActiveBytes => _activeBytes;
        public int EvictionsThisFrame => _evictionsThisFrame;
        public int PinnedCount => _pinnedCount;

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

        public bool IsPinned(TKey key) => _keyToNode.TryGetValue(key, out var nodeIdx) && _nodes[nodeIdx].Pinned != 0;

        public bool Pin(TKey key)
        {
            if (!_keyToNode.TryGetValue(key, out var nodeIdx))
            {
                return false;
            }

            if (_nodes[nodeIdx].Pinned == 0)
            {
                _nodes[nodeIdx].Pinned = 1;
                _pinnedCount++;
            }

            return true;
        }

        public bool Unpin(TKey key)
        {
            if (!_keyToNode.TryGetValue(key, out var nodeIdx))
            {
                return false;
            }

            if (_nodes[nodeIdx].Pinned != 0)
            {
                _nodes[nodeIdx].Pinned = 0;
                _pinnedCount--;
            }

            return true;
        }

        public void UnpinAll()
        {
            if (_pinnedCount == 0)
            {
                return;
            }

            var cursor = _head;
            while (cursor >= 0)
            {
                _nodes[cursor].Pinned = 0;
                cursor = _nodes[cursor].Next;
            }

            _pinnedCount = 0;
        }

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
            if (!TryTouchOrInsert(key, payloadIndex, byteSize, pin: false, evictedOut))
            {
                throw new InvalidOperationException("CrowdLruPool cannot evict pinned entries to insert a new key.");
            }
        }

        public bool TryTouchOrInsert(
            TKey key,
            int payloadIndex,
            long byteSize,
            bool pin = false,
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
                if (pin && _nodes[existingIdx].Pinned == 0)
                {
                    _nodes[existingIdx].Pinned = 1;
                    _pinnedCount++;
                }

                MoveToFront(existingIdx);
                EvictUntilWithinCaps(evictedOut, protectedNode: existingIdx);
                return true;
            }

            if (!CanEvictForIncoming(clampedBytes))
            {
                return false;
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
                Pinned = pin ? (byte)1 : (byte)0,
            };
            if (pin)
            {
                _pinnedCount++;
            }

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
            return true;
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
                _nodes[i].Pinned = 0;
                _freeNodes.Push(i);
            }

            _head = -1;
            _tail = -1;
            _activeCount = 0;
            _activeBytes = 0L;
            _pinnedCount = 0;
        }

        private bool CanEvictForIncoming(long incomingBytes)
        {
            var simCount = _activeCount;
            var simBytes = _activeBytes;
            var cursor = _tail;
            while (simCount >= _maxEntries || (simCount > 0 && simBytes + incomingBytes > _maxBytes))
            {
                while (cursor >= 0 && _nodes[cursor].Pinned != 0)
                {
                    cursor = _nodes[cursor].Prev;
                }

                if (cursor < 0)
                {
                    return false;
                }

                simBytes -= _nodes[cursor].ByteSize;
                simCount--;
                cursor = _nodes[cursor].Prev;
            }

            return true;
        }

        private int FindEvictableTail(int protectedNode)
        {
            var cursor = _tail;
            while (cursor >= 0 && (cursor == protectedNode || _nodes[cursor].Pinned != 0))
            {
                cursor = _nodes[cursor].Prev;
            }

            return cursor;
        }

        private void EvictForIncoming(long incomingBytes, List<(TKey Key, int PayloadIndex)>? evictedOut)
        {
            while (_activeCount >= _maxEntries || (_activeCount > 0 && _activeBytes + incomingBytes > _maxBytes))
            {
                var victim = FindEvictableTail(protectedNode: -1);
                if (victim < 0)
                {
                    break;
                }

                var victimKey = _nodes[victim].Key;
                var victimPayload = _nodes[victim].PayloadIndex;
                UnlinkAndRelease(victim);
                _evictionsThisFrame++;
                evictedOut?.Add((victimKey, victimPayload));
            }
        }

        private void EvictUntilWithinCaps(List<(TKey Key, int PayloadIndex)>? evictedOut, int protectedNode)
        {
            while (_activeCount > _maxEntries || _activeBytes > _maxBytes)
            {
                var victim = FindEvictableTail(protectedNode);
                if (victim < 0)
                {
                    break;
                }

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
            if (_nodes[nodeIdx].Pinned != 0)
            {
                _nodes[nodeIdx].Pinned = 0;
                _pinnedCount--;
            }

            _nodes[nodeIdx].Active = 0;
            _nodes[nodeIdx].Prev = -1;
            _nodes[nodeIdx].Next = -1;
            _freeNodes.Push(nodeIdx);
        }
    }
}
