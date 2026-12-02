using System;
using System.Collections.Generic;

namespace UnityKits.EaseChain.Internal
{
    internal sealed class SlotStore<TValue, TInterpolator, TState>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        private TweenSlot<TValue, TInterpolator, TState>[] _slots = new TweenSlot<TValue, TInterpolator, TState>[16];
        private int _nextUnused;
        private readonly Stack<int> _free = new Stack<int>();
        private readonly List<int> _deferredFree = new List<int>();

        public TweenSlot<TValue, TInterpolator, TState>[] Slots => _slots;

        public int Capacity => _slots.Length;

        public int NextUnused => _nextUnused;

        public int Allocate()
        {
            if (_free.Count > 0)
            {
                return _free.Pop();
            }
            if (_nextUnused >= _slots.Length)
            {
                Array.Resize(ref _slots, _slots.Length * 2);
            }
            return _nextUnused++;
        }

        public void Free(int index)
        {
            if (TweenEngine.InPass)
            {
                _deferredFree.Add(index);
            }
            else
            {
                _free.Push(index);
            }
        }

        public void EndPass()
        {
            for (int i = 0; i < _deferredFree.Count; i++)
            {
                _free.Push(_deferredFree[i]);
            }
            _deferredFree.Clear();
        }
    }
}
