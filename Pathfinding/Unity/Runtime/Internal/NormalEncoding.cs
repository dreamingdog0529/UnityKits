using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal static class NormalEncoding
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Encode(float3 normal)
        {
            var lenSq = math.lengthsq(normal);
            if (lenSq < 1e-8f)
            {
                return 0;
            }

            var n = normal * math.rsqrt(lenSq);
            var sum = math.abs(n.x) + math.abs(n.y) + math.abs(n.z);
            var p = n.xy / sum;
            if (n.z < 0f)
            {
                var sx = p.x >= 0f ? 1f : -1f;
                var sy = p.y >= 0f ? 1f : -1f;
                p = new float2((1f - math.abs(p.y)) * sx, (1f - math.abs(p.x)) * sy);
            }

            var qx = (uint)math.clamp((int)math.round((p.x * 0.5f + 0.5f) * 14f), 0, 14);
            var qy = (uint)math.clamp((int)math.round((p.y * 0.5f + 0.5f) * 14f), 0, 14);
            return (byte)(qx | (qy << 4));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 Decode(byte encoded)
        {
            var qx = math.min(encoded & 0x0Fu, 14u) / 14f;
            var qy = math.min((encoded >> 4) & 0x0Fu, 14u) / 14f;
            var p = new float2(qx * 2f - 1f, qy * 2f - 1f);
            var n = new float3(p.x, p.y, 1f - math.abs(p.x) - math.abs(p.y));
            if (n.z < 0f)
            {
                var sx = n.x >= 0f ? 1f : -1f;
                var sy = n.y >= 0f ? 1f : -1f;
                n.x = (1f - math.abs(p.y)) * sx;
                n.y = (1f - math.abs(p.x)) * sy;
            }

            return math.normalizesafe(n, new float3(0f, 1f, 0f));
        }
    }
}
