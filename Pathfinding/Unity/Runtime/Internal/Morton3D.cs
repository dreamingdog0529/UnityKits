using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal static class Morton3D
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Encode(int x, int y, int z) => (int)(Part1By2((uint)x & 0xFu) | (Part1By2((uint)y & 0xFu) << 1) | (Part1By2((uint)z & 0xFu) << 2));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Encode(int3 local) => Encode(local.x, local.y, local.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 Decode(int code)
        {
            var c = (uint)code;
            return new int3((int)Compact1By2(c), (int)Compact1By2(c >> 1), (int)Compact1By2(c >> 2));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Part1By2(uint n)
        {
            n &= 0xFu;
            n = (n | (n << 4)) & 0x000000C3u;
            n = (n | (n << 2)) & 0x00000249u;
            return n;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Compact1By2(uint n)
        {
            n &= 0x00000249u;
            n = (n | (n >> 2)) & 0x000000C3u;
            n = (n | (n >> 4)) & 0x0000000Fu;
            return n;
        }
    }
}
