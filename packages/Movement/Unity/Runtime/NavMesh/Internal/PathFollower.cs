using System;
using UnityEngine;

namespace UnityKits.Movement
{
    // 距離はすべて平面で測る。角はメッシュ表面の高さにありモーターの位置はカプセル中心で上にあるため、高さの差を距離に混ぜると到達判定がずれる
    internal sealed class PathFollower
    {
        private Vector3[] _corners = Array.Empty<Vector3>();
        private int _count;
        private int _index;

        public bool HasPath => _index < _count;

        public Vector3 CurrentCorner => HasPath ? _corners[_index] : Vector3.zero;

        public Vector3 SegmentStart => _index > 0 && HasPath ? _corners[_index - 1] : CurrentCorner;

        public void SetPath(Vector3[] corners)
        {
            SetPath(corners, corners != null ? corners.Length : 0);
        }

        public void SetPath(Vector3[] corners, int count)
        {
            if (corners == null || count <= 0)
            {
                _corners = Array.Empty<Vector3>();
                _count = 0;
                _index = 0;
                return;
            }

            _corners = corners;
            _count = Math.Min(count, corners.Length);
            _index = 0;
        }

        public void Clear()
        {
            _corners = Array.Empty<Vector3>();
            _count = 0;
            _index = 0;
        }

        public bool Advance(Vector3 position, float cornerReachDistance, float stoppingDistance)
        {
            while (_index < _count - 1 && PlanarDistance(position, _corners[_index]) <= cornerReachDistance)
            {
                _index++;
            }

            if (!HasPath)
            {
                return true;
            }

            return _index == _count - 1 && PlanarDistance(position, _corners[_index]) <= stoppingDistance;
        }

        public float RemainingDistance(Vector3 position)
        {
            if (!HasPath)
            {
                return 0f;
            }

            var total = PlanarDistance(position, _corners[_index]);
            for (var i = _index; i < _count - 1; i++)
            {
                total += PlanarDistance(_corners[i], _corners[i + 1]);
            }

            return total;
        }

        private static float PlanarDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
