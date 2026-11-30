using UnityEngine;

namespace UnityKits.Movement.NavMesh
{
    // NavMesh の経路の角を順にたどるだけの記録係。距離はすべて平面（XZ）で測る。
    // 角はメッシュ表面の高さにあり、モーターの位置はカプセル中心で約1m上にあるため、
    // 高さの差を距離に混ぜると到達判定がずれる。
    internal sealed class PathFollower
    {
        private Vector3[] _corners = new Vector3[0];
        private int _index;

        public bool HasPath => _index < _corners.Length;

        public Vector3 CurrentCorner => HasPath ? _corners[_index] : Vector3.zero;

        // 現在の角へ向かう区間の始点。先頭の角ではその角自身。
        public Vector3 SegmentStart => _index > 0 && HasPath ? _corners[_index - 1] : CurrentCorner;

        public void SetPath(Vector3[] corners)
        {
            _corners = corners ?? new Vector3[0];
            _index = 0;
        }

        public void Clear()
        {
            _corners = new Vector3[0];
            _index = 0;
        }

        // 中間の角は cornerReachDistance 以内なら通過したことにする。
        // 最後の角は stoppingDistance 以内で到着とする。到着したら true。
        public bool Advance(Vector3 position, float cornerReachDistance, float stoppingDistance)
        {
            while (
                _index < _corners.Length - 1
                && PlanarDistance(position, _corners[_index]) <= cornerReachDistance
            )
            {
                _index++;
            }

            if (!HasPath)
            {
                return true;
            }

            return PlanarDistance(position, _corners[_index]) <= stoppingDistance;
        }

        public float RemainingDistance(Vector3 position)
        {
            if (!HasPath)
            {
                return 0f;
            }

            var total = PlanarDistance(position, _corners[_index]);
            for (var i = _index; i < _corners.Length - 1; i++)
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
