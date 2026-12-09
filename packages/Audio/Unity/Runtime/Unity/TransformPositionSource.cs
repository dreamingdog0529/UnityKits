using System;
using UnityEngine;

namespace UnityKits.Audio
{
    public sealed class TransformPositionSource : IAudioPositionSource
    {
        private readonly Transform _target;

        public TransformPositionSource(Transform target)
        {
            _target = target != null ? target : throw new ArgumentNullException(nameof(target));
        }

        public bool TryGetPosition(out AudioPosition position)
        {
            // Unity's overloaded == operator detects destroyed native objects where C# null checks fail.
            if (_target == null)
            {
                position = default;
                return false;
            }

            var worldPosition = _target.position;
            position = new AudioPosition(worldPosition.x, worldPosition.y, worldPosition.z);
            return true;
        }
    }
}
