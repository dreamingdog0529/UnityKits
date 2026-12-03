using System.Collections.Generic;
using LitMotion;
using UnityEngine;

namespace UnityKits.LitMotion
{
    internal static class ReplacePreviousRegistry
    {
        private static readonly Dictionary<(Object Target, int Property), MotionHandle> _handles = new Dictionary<(Object Target, int Property), MotionHandle>();

        public static void Claim(Object target, int property, MotionHandle newHandle)
        {
            var key = (target, property);
            while (_handles.TryGetValue(key, out MotionHandle current) && current.IsActive() && !current.Equals(newHandle))
            {
                _handles.Remove(key);
                current.Cancel();
            }
            _handles[key] = newHandle;
        }

        public static void Clear()
        {
            _handles.Clear();
        }
    }
}
