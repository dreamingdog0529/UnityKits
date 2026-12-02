using System;
using System.Collections.Generic;
using UnityKits.EaseChain.Internal;

namespace UnityKits.EaseChain
{
    public static class TweenEngine
    {
        private static int _currentPass;
        private static int _callbackDepth;
        private static bool _deferUpdated;

        public static event Action? Updated;

        public static event Action<TweenFinishInfo>? Finished;

        internal static int CurrentPass => _currentPass;

        internal static bool InPass { get; private set; }

        internal static int CallbackDepth => _callbackDepth;

        internal static void EnterCallback()
        {
            _callbackDepth++;
        }

        internal static void ExitCallback()
        {
            _callbackDepth--;
        }

        public static int ActiveCount
        {
            get
            {
                int total = 0;
                List<IPool> pools = PoolRegistry.All;
                for (int i = 0; i < pools.Count; i++)
                {
                    total += pools[i].ActiveCount;
                }
                return total;
            }
        }

        internal static void Update(float deltaTime)
        {
            UpdateChannel(deltaTime, false);
        }

        internal static void UpdateUnscaled(float deltaTime)
        {
            UpdateChannel(deltaTime, true);
        }

        internal static void UpdateBoth(float deltaTime, float unscaledDeltaTime)
        {
            _deferUpdated = true;
            try
            {
                UpdateChannel(deltaTime, false);
            }
            finally
            {
                _deferUpdated = false;
            }
            UpdateChannel(unscaledDeltaTime, true);
        }

        public static void Clear()
        {
            var live = new List<TweenHandle>();
            List<IPool> pools = PoolRegistry.All;
            for (int i = 0; i < pools.Count; i++)
            {
                pools[i].CollectLive(live);
            }
            for (int i = 0; i < live.Count; i++)
            {
                live[i].Cancel();
            }
        }

        internal static void RaiseFinished(TweenFinishInfo info)
        {
            Action<TweenFinishInfo>? handler = Finished;
            if (handler == null)
            {
                return;
            }
            EnterCallback();
            try
            {
                handler(info);
            }
            finally
            {
                ExitCallback();
            }
        }

        internal static void DrainAllPending()
        {
            List<IPool> pools = PoolRegistry.All;
            bool any = true;
            while (any)
            {
                any = false;
                for (int i = 0; i < pools.Count; i++)
                {
                    if (pools[i].DrainPending())
                    {
                        any = true;
                    }
                }
            }
        }

        private static void UpdateChannel(float deltaTime, bool unscaledChannel)
        {
            if (deltaTime < 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            _currentPass++;
            InPass = true;
            try
            {
                List<IPool> pools = PoolRegistry.All;
                for (int i = 0; i < pools.Count; i++)
                {
                    pools[i].Update(deltaTime, unscaledChannel);
                }
                DrainAllPending();
                for (int i = 0; i < pools.Count; i++)
                {
                    pools[i].EndPass();
                }
            }
            finally
            {
                InPass = false;
                DrainAllPending();
            }

            Action? handler = _deferUpdated ? null : Updated;
            if (handler != null)
            {
                EnterCallback();
                try
                {
                    handler();
                }
                finally
                {
                    ExitCallback();
                }
            }
            DrainAllPending();
        }
    }
}
